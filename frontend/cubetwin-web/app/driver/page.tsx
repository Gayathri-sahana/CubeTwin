"use client";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Clock,
  Flag,
  History,
  Loader2,
  MapPin,
  Navigation,
  Package,
  RefreshCw,
  SkipForward,
  Truck as TruckIcon,
  User,
  Warehouse,
  X,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import {
  getDriverPortalDashboard,
  getDriverPortalRoute,
  reportDriverPortalDeliveryException,
  updateDriverPortalStopStatus,
} from "@/lib/api/driver-portal";
import { getParcels } from "@/lib/api/parcels";
import {
  getRoute,
  getRoutes,
  reportDeliveryException,
  updateRouteStop,
} from "@/lib/api/routes";
import { getTrucks } from "@/lib/api/trucks";
import { getTruckAssignedDriver } from "@/lib/api/drivers";
import type { TruckAssignedDriver } from "@/lib/types/driver";
import {
  isActiveRouteStatus,
  type RouteDetail,
  type RouteStop,
  type RouteStopParcel,
  type RouteStopStatus,
  type RouteSummary,
} from "@/lib/types/route";
import { truckStatusLabels, type Truck } from "@/lib/types/truck";
import {
  buildParcelLookupMap,
  calculateTruckVolumeM3,
  computeDriverRouteProgress,
  sortStopsBySequence,
  type DriverIdentityContext,
  type ParcelDimensionInfo,
} from "@/lib/utils/driver-dashboard";
import { formatDimensionsM } from "@/lib/utils/units";
import StatusBadge from "@/components/parcels/StatusBadge";
import {
  RouteStatusBadge,
  RouteStopStatusBadge,
} from "@/components/routes/RouteStatusBadge";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function formatDateTime(iso: string | null) {
  if (!iso) return null;
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
}

type ConfirmStopAction = {
  stop: RouteStop;
  targetStatus: Extract<RouteStopStatus, "Completed" | "Skipped">;
};

export default function DriverDashboardPage() {
  const { user } = useAuth();
  const isAuthenticatedDriver = user?.role === "Driver";
  const identityContext: DriverIdentityContext = isAuthenticatedDriver
    ? { mode: "authenticated_driver", authenticatedDriverId: user?.driverId ?? null }
    : { mode: "supervisor_preview", authenticatedDriverId: null };

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [routes, setRoutes] = useState<RouteSummary[]>([]);
  const [parcelLookup, setParcelLookup] = useState<
    Map<string, ParcelDimensionInfo>
  >(() => new Map());
  const [expandedStops, setExpandedStops] = useState<Record<string, boolean>>(
    {},
  );
  const [selectedTruckId, setSelectedTruckId] = useState("");
  const [assignedDriver, setAssignedDriver] = useState<TruckAssignedDriver | null>(
    null,
  );
  const [assignedDriverLoading, setAssignedDriverLoading] = useState(false);
  const [viewMode, setViewMode] = useState<"active" | "completed">("active");
  const [selectedRouteId, setSelectedRouteId] = useState("");

  const [routeDetail, setRouteDetail] = useState<RouteDetail | null>(null);
  const [loadingInitial, setLoadingInitial] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [initialError, setInitialError] = useState("");

  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState("");

  const [bannerMessage, setBannerMessage] = useState("");
  const [actionError, setActionError] = useState("");
  const bannerTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  // Stop status update state
  const [arrivingStopId, setArrivingStopId] = useState<string | null>(null);
  const [confirmAction, setConfirmAction] = useState<ConfirmStopAction | null>(
    null,
  );
  const [confirmBusy, setConfirmBusy] = useState(false);
  const [confirmError, setConfirmError] = useState("");

  // Delivery exception modal state
  const [exceptionTarget, setExceptionTarget] = useState<{
    stop: RouteStop;
    parcel: RouteStopParcel;
  } | null>(null);
  const [exceptionReason, setExceptionReason] = useState("");
  const [exceptionDriverName, setExceptionDriverName] = useState("");
  const [exceptionBusy, setExceptionBusy] = useState(false);
  const [exceptionError, setExceptionError] = useState("");

  function showBanner(message: string) {
    setBannerMessage(message);
    if (bannerTimer.current) clearTimeout(bannerTimer.current);
    bannerTimer.current = setTimeout(() => setBannerMessage(""), 5000);
  }

  useEffect(() => {
    return () => {
      if (bannerTimer.current) clearTimeout(bannerTimer.current);
    };
  }, []);

  // Load live data: authenticated Drivers use /api/driver/me/* exclusively;
  // Administrators and Supervisors use Supervisor Preview across fleet endpoints.
  const loadPortalOrFleetData = useCallback(async () => {
    if (isAuthenticatedDriver) {
      const dash = await getDriverPortalDashboard();
      const firstRouteTruck = dash.routes[0]?.truck ?? null;
      const driverTruckList: Truck[] = dash.currentAssignment
        ? [
            {
              id: dash.currentAssignment.truckId,
              truckCode: dash.currentAssignment.truckCode,
              registrationNumber: dash.currentAssignment.registrationNumber,
              truckType: dash.currentAssignment.truckType,
              lengthM: 0,
              widthM: 0,
              heightM: 0,
              maxWeightCapacityKg: firstRouteTruck?.maxWeightCapacity ?? 0,
              status: firstRouteTruck?.status ?? "Available",
              parcelCount: dash.routes.reduce((acc, r) => acc + r.parcelCount, 0),
              assignedWeight: dash.routes.reduce((acc, r) => acc + r.assignedWeight, 0),
              remainingWeight: 0,
              assignedDriverId: dash.driver.driverId,
              assignedDriverCode: dash.driver.driverCode,
              assignedDriverName: dash.driver.fullName,
            },
          ]
        : [];

      setTrucks(driverTruckList);
      setRoutes(dash.routes);
      setParcelLookup(new Map());
      setSelectedTruckId(dash.currentAssignment?.truckId ?? "");
      setAssignedDriver(
        dash.currentAssignment
          ? {
              truckId: dash.currentAssignment.truckId,
              truckCode: dash.currentAssignment.truckCode,
              hasAssignedDriver: true,
              assignmentId: dash.currentAssignment.assignmentId,
              driverId: dash.driver.driverId,
              driverCode: dash.driver.driverCode,
              fullName: dash.driver.fullName,
              phoneNumber: dash.driver.phoneNumber,
              licenceStatus: dash.driver.licenceStatus as TruckAssignedDriver["licenceStatus"],
              assignedAtUtc: dash.currentAssignment.assignedAtUtc,
            }
          : null,
      );
      return dash.routes;
    }

    const [truckList, routeList, parcelList] = await Promise.all([
      getTrucks(),
      getRoutes(),
      getParcels(),
    ]);
    setTrucks(truckList);
    setRoutes(routeList);
    setParcelLookup(buildParcelLookupMap(parcelList));

    setSelectedTruckId((prev) => {
      if (prev && truckList.some((t) => t.id === prev)) return prev;
      const truckWithActiveRoute = truckList.find((t) =>
        routeList.some(
          (r) => r.truckId === t.id && isActiveRouteStatus(r.status),
        ),
      );
      return truckWithActiveRoute?.id ?? truckList[0]?.id ?? "";
    });
    return routeList;
  }, [isAuthenticatedDriver]);

  useEffect(() => {
    let cancelled = false;
    const run = async () => {
      await loadPortalOrFleetData();
    };
    Promise.resolve()
      .then(run)
      .then(() => {
        if (!cancelled) setInitialError("");
      })
      .catch((error) => {
        if (!cancelled) {
          setInitialError(
            errorText(error, "Could not load trucks and assigned routes."),
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoadingInitial(false);
      });
    return () => {
      cancelled = true;
    };
  }, [loadPortalOrFleetData]);

  const selectedTruck = useMemo(
    () => trucks.find((t) => t.id === selectedTruckId) ?? null,
    [trucks, selectedTruckId],
  );

  useEffect(() => {
    if (isAuthenticatedDriver || !selectedTruckId) return;
    let cancelled = false;
    getTruckAssignedDriver(selectedTruckId)
      .then((info) => {
        if (!cancelled) setAssignedDriver(info);
      })
      .catch(() => {
        if (!cancelled) setAssignedDriver(null);
      })
      .finally(() => {
        if (!cancelled) setAssignedDriverLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [selectedTruckId, isAuthenticatedDriver]);

  // Strictly scope routes to the selected truck only.
  const truckActiveRoutes = useMemo(
    () =>
      routes.filter(
        (r) => r.truckId === selectedTruckId && isActiveRouteStatus(r.status),
      ),
    [routes, selectedTruckId],
  );

  const truckCompletedRoutes = useMemo(
    () =>
      routes.filter(
        (r) => r.truckId === selectedTruckId && r.status === "Completed",
      ),
    [routes, selectedTruckId],
  );

  const visibleRoutes =
    viewMode === "active" ? truckActiveRoutes : truckCompletedRoutes;

  // Determine the effective route ID to display for the current truck and mode.
  const activeRouteId = useMemo(() => {
    if (visibleRoutes.length === 0) return "";
    if (visibleRoutes.some((r) => r.id === selectedRouteId)) {
      return selectedRouteId;
    }
    return visibleRoutes[0].id;
  }, [visibleRoutes, selectedRouteId]);

  // Fetch full route details whenever the effective route changes.
  useEffect(() => {
    if (!activeRouteId) {
      return;
    }
    let cancelled = false;
    const fetchDetail = isAuthenticatedDriver
      ? getDriverPortalRoute(activeRouteId)
      : getRoute(activeRouteId);
    fetchDetail
      .then((detail) => {
        if (!cancelled) {
          setRouteDetail(detail);
          setDetailError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setDetailError(
            errorText(error, "Could not load stop and parcel details."),
          );
        }
      })
      .finally(() => {
        if (!cancelled) setDetailLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [activeRouteId, isAuthenticatedDriver]);

  const displayedDetail =
    activeRouteId && routeDetail?.id === activeRouteId ? routeDetail : null;

  const orderedStops = useMemo(
    () => (displayedDetail ? sortStopsBySequence(displayedDetail.stops) : []),
    [displayedDetail],
  );

  const routeProgress = useMemo(
    () => computeDriverRouteProgress(displayedDetail),
    [displayedDetail],
  );

  const selectedTruckVolumeM3 = useMemo(
    () => calculateTruckVolumeM3(selectedTruck),
    [selectedTruck],
  );

  const primaryActiveRoute = truckActiveRoutes[0] ?? null;

  function isStopExpanded(stop: RouteStop, isNext: boolean) {
    if (stop.id in expandedStops) return expandedStops[stop.id];
    return isNext || stop.parcels.length > 0;
  }

  function toggleStopExpanded(stopId: string, currentlyExpanded: boolean) {
    setExpandedStops((prev) => ({ ...prev, [stopId]: !currentlyExpanded }));
  }

  const routeActive = displayedDetail
    ? isActiveRouteStatus(displayedDetail.status)
    : false;

  const reloadAll = useCallback(async () => {
    try {
      const routeList = await loadPortalOrFleetData();
      setInitialError("");

      const targetId = activeRouteId;
      if (targetId && routeList.some((r) => r.id === targetId)) {
        const detail = isAuthenticatedDriver
          ? await getDriverPortalRoute(targetId)
          : await getRoute(targetId);
        setRouteDetail(detail);
        setDetailError("");
      }
    } catch (error) {
      setInitialError(
        errorText(error, "Could not refresh driver dashboard data."),
      );
    } finally {
      setLoadingInitial(false);
      setRefreshing(false);
      setDetailLoading(false);
    }
  }, [activeRouteId, isAuthenticatedDriver, loadPortalOrFleetData]);

  function handleRetryInitial() {
    setLoadingInitial(true);
    setInitialError("");
    void reloadAll();
  }

  function handleRefresh() {
    if (loadingInitial || refreshing) return;
    setRefreshing(true);
    setActionError("");
    void reloadAll();
  }

  function handleRetryDetail() {
    if (!activeRouteId) return;
    setDetailLoading(true);
    setDetailError("");
    const fetchDetail = isAuthenticatedDriver
      ? getDriverPortalRoute(activeRouteId)
      : getRoute(activeRouteId);
    fetchDetail
      .then((detail) => {
        setRouteDetail(detail);
        setDetailError("");
      })
      .catch((error) => {
        setDetailError(
          errorText(error, "Could not load stop and parcel details."),
        );
      })
      .finally(() => {
        setDetailLoading(false);
      });
  }

  function handleTruckChange(nextTruckId: string) {
    setSelectedTruckId(nextTruckId);
    setSelectedRouteId("");
    setRouteDetail(null);
    setAssignedDriver(null);
    setDetailError("");
    setActionError("");
  }

  function handleViewModeChange(nextMode: "active" | "completed") {
    setViewMode(nextMode);
    setSelectedRouteId("");
    setActionError("");
  }

  function handleSelectRoute(routeId: string) {
    if (routeId === activeRouteId) return;
    setSelectedRouteId(routeId);
    setDetailLoading(true);
    setDetailError("");
    setActionError("");
  }

  async function handleMarkArrived(stop: RouteStop) {
    if (!displayedDetail || arrivingStopId || confirmBusy) return;
    setArrivingStopId(stop.id);
    setActionError("");
    try {
      if (isAuthenticatedDriver) {
        await updateDriverPortalStopStatus(
          displayedDetail.id,
          stop.id,
          "Arrived",
          stop.actualArrival ?? new Date().toISOString(),
        );
      } else {
        await updateRouteStop(displayedDetail.id, stop.id, {
          stopName: stop.stopName,
          destination: stop.destination,
          address: stop.address,
          sequenceNumber: stop.sequenceNumber,
          status: "Arrived",
          estimatedArrival: stop.estimatedArrival,
          actualArrival: stop.actualArrival ?? new Date().toISOString(),
        });
      }
      await reloadAll();
      emitNotificationsUpdated();
      showBanner(`Stop #${stop.sequenceNumber} (${stop.stopName}) marked Arrived.`);
    } catch (error) {
      setActionError(errorText(error, "Could not mark stop as Arrived."));
    } finally {
      setArrivingStopId(null);
    }
  }

  function askConfirmStopAction(
    stop: RouteStop,
    targetStatus: Extract<RouteStopStatus, "Completed" | "Skipped">,
  ) {
    setConfirmError("");
    setConfirmAction({ stop, targetStatus });
  }

  async function executeConfirmedStopAction() {
    if (!displayedDetail || !confirmAction || confirmBusy) return;
    setConfirmBusy(true);
    setConfirmError("");
    const { stop, targetStatus } = confirmAction;
    try {
      if (isAuthenticatedDriver) {
        await updateDriverPortalStopStatus(
          displayedDetail.id,
          stop.id,
          targetStatus,
          targetStatus === "Completed"
            ? stop.actualArrival ?? new Date().toISOString()
            : stop.actualArrival,
        );
      } else {
        await updateRouteStop(displayedDetail.id, stop.id, {
          stopName: stop.stopName,
          destination: stop.destination,
          address: stop.address,
          sequenceNumber: stop.sequenceNumber,
          status: targetStatus,
          estimatedArrival: stop.estimatedArrival,
          actualArrival:
            targetStatus === "Completed"
              ? stop.actualArrival ?? new Date().toISOString()
              : stop.actualArrival,
        });
      }
      setConfirmAction(null);
      await reloadAll();
      emitNotificationsUpdated();
      showBanner(
        targetStatus === "Completed"
          ? `Stop #${stop.sequenceNumber} (${stop.stopName}) marked Completed.`
          : `Stop #${stop.sequenceNumber} (${stop.stopName}) marked Skipped.`,
      );
    } catch (error) {
      setConfirmError(
        errorText(error, `Could not mark stop as ${targetStatus}.`),
      );
    } finally {
      setConfirmBusy(false);
    }
  }

  function openExceptionModal(stop: RouteStop, parcel: RouteStopParcel) {
    setExceptionTarget({ stop, parcel });
    setExceptionReason("");
    setExceptionDriverName(
      assignedDriver?.hasAssignedDriver && assignedDriver.fullName
        ? assignedDriver.fullName
        : selectedTruck?.assignedDriverName ?? "",
    );
    setExceptionError("");
  }

  async function submitDeliveryException() {
    if (!displayedDetail || !exceptionTarget || exceptionBusy) return;
    const trimmedReason = exceptionReason.trim();
    if (!trimmedReason) {
      setExceptionError(
        "Reason is required when reporting a delivery exception.",
      );
      return;
    }

    setExceptionBusy(true);
    setExceptionError("");
    try {
      const alert = isAuthenticatedDriver
        ? await reportDriverPortalDeliveryException(
            displayedDetail.id,
            exceptionTarget.stop.id,
            exceptionTarget.parcel.parcelId,
            trimmedReason,
          )
        : await reportDeliveryException(
            displayedDetail.id,
            exceptionTarget.stop.id,
            exceptionTarget.parcel.parcelId,
            {
              reason: trimmedReason,
              actorDisplayName: exceptionDriverName.trim() || undefined,
            },
          );
      setExceptionTarget(null);
      await reloadAll();
      emitNotificationsUpdated();
      showBanner(
        `Delivery exception reported for ${exceptionTarget.parcel.trackingNumber} (Alert ${alert.alertCode}).`,
      );
    } catch (error) {
      setExceptionError(
        errorText(error, "Could not report delivery exception."),
      );
    } finally {
      setExceptionBusy(false);
    }
  }

  return (
    <div className="mx-auto max-w-4xl space-y-5">
      {/* Header & Supervisor Preview badge */}
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="text-xl font-semibold text-slate-900">
              Driver Dashboard
            </h1>
            <span className="inline-flex items-center gap-1 rounded-full border border-blue-200 bg-blue-50 px-2.5 py-0.5 text-xs font-medium text-blue-800">
              <Navigation className="h-3 w-3" />
              {identityContext.mode === "supervisor_preview"
                ? "Supervisor Preview"
                : "Authenticated Driver"}
            </span>
          </div>
          <p className="mt-1 text-sm text-slate-500">
            {identityContext.mode === "supervisor_preview"
              ? "Supervisor preview of an assigned driver's operational view."
              : "Your assigned truck, delivery stops, parcels, and exception reporting."}
          </p>
        </div>

        <button
          type="button"
          onClick={handleRefresh}
          disabled={loadingInitial || refreshing}
          className="inline-flex min-h-[44px] items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
        >
          <RefreshCw
            className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
          />
          Refresh
        </button>
      </section>

      {/* Truck Assignment (Read-Only for Drivers; Selector for Supervisor Preview) */}
      <section className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {isAuthenticatedDriver ? (
            <div className="block">
              <span className="mb-1.5 flex items-center gap-1.5 text-xs font-medium uppercase tracking-wide text-slate-600">
                <TruckIcon className="h-3.5 w-3.5 text-blue-600" />
                Assigned Truck
              </span>
              <div className="flex min-h-[44px] items-center justify-between rounded-lg border border-slate-200 bg-slate-50 px-3 py-2 text-sm">
                {loadingInitial ? (
                  <span className="text-slate-500">Loading assigned truck...</span>
                ) : selectedTruck ? (
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-semibold text-slate-900">
                      {selectedTruck.truckCode}
                    </span>
                    <span className="text-xs text-slate-500">
                      ({selectedTruck.registrationNumber})
                    </span>
                    <span className="rounded bg-blue-100 px-1.5 py-0.5 text-xs font-medium text-blue-800">
                      {truckStatusLabels[selectedTruck.status]}
                    </span>
                  </div>
                ) : (
                  <span className="font-medium text-amber-700">
                    No truck currently assigned to your driver profile
                  </span>
                )}
              </div>
            </div>
          ) : (
            <label className="block">
              <span className="mb-1.5 flex items-center gap-1.5 text-xs font-medium uppercase tracking-wide text-slate-600">
                <TruckIcon className="h-3.5 w-3.5 text-blue-600" />
                Preview Truck (Supervisor Mode)
              </span>
              <select
                value={selectedTruckId}
                onChange={(e) => handleTruckChange(e.target.value)}
                disabled={loadingInitial || trucks.length === 0}
                className="min-h-[44px] w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500 disabled:bg-slate-50 disabled:text-slate-500"
              >
                {trucks.length === 0 ? (
                  <option value="">No trucks available</option>
                ) : (
                  trucks.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.truckCode} ({t.registrationNumber}) —{" "}
                      {truckStatusLabels[t.status]}
                    </option>
                  ))
                )}
              </select>
            </label>
          )}

          <div className="block">
            <span className="mb-1.5 flex items-center gap-1.5 text-xs font-medium uppercase tracking-wide text-slate-600">
              <User className="h-3.5 w-3.5 text-blue-600" />
              Assigned Driver
            </span>
            <div className="flex min-h-[44px] items-center justify-between rounded-lg border border-slate-200 bg-slate-50 px-3 py-2 text-sm">
              {assignedDriverLoading ? (
                <span className="text-slate-500">Checking driver assignment...</span>
              ) : assignedDriver?.hasAssignedDriver ? (
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-semibold text-slate-900">
                    {assignedDriver.fullName}
                  </span>
                  <span className="rounded bg-blue-100 px-1.5 py-0.5 font-mono text-xs font-medium text-blue-800">
                    {assignedDriver.driverCode}
                  </span>
                  {assignedDriver.phoneNumber && (
                    <span className="text-xs text-slate-500">
                      {assignedDriver.phoneNumber}
                    </span>
                  )}
                </div>
              ) : (
                <span className="font-medium text-amber-700">
                  Unassigned Driver — No active driver assigned to this truck
                </span>
              )}
            </div>
          </div>
        </div>

        {/* Driver & Vehicle Information */}
        {selectedTruck && (
          <div className="mt-4 space-y-3 border-t border-slate-100 pt-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex flex-wrap items-center gap-2">
                <h2 className="text-xs font-semibold uppercase tracking-wide text-slate-600">
                  Driver &amp; Vehicle Information
                </h2>
                <span
                  className={`rounded-full border px-2 py-0.5 text-[10px] font-medium ${
                    assignedDriver?.hasAssignedDriver
                      ? "border-emerald-200 bg-emerald-50 text-emerald-700"
                      : "border-amber-200 bg-amber-50 text-amber-800"
                  }`}
                >
                  {assignedDriver?.hasAssignedDriver
                    ? `Assigned Driver (${assignedDriver.driverCode})`
                    : "Unassigned Driver"}
                </span>
              </div>
              <div className="inline-flex rounded-lg border border-slate-200 bg-slate-50 p-1">
                <button
                  type="button"
                  onClick={() => handleViewModeChange("active")}
                  className={`min-h-[36px] rounded-md px-3 text-xs font-medium transition-colors ${
                    viewMode === "active"
                      ? "bg-white text-slate-900 shadow-sm"
                      : "text-slate-600 hover:text-slate-900"
                  }`}
                >
                  Active Routes ({truckActiveRoutes.length})
                </button>
                <button
                  type="button"
                  onClick={() => handleViewModeChange("completed")}
                  className={`inline-flex min-h-[36px] items-center gap-1.5 rounded-md px-3 text-xs font-medium transition-colors ${
                    viewMode === "completed"
                      ? "bg-white text-slate-900 shadow-sm"
                      : "text-slate-600 hover:text-slate-900"
                  }`}
                >
                  <History className="h-3.5 w-3.5" />
                  Completed History ({truckCompletedRoutes.length})
                </button>
              </div>
            </div>

            <div className="grid grid-cols-2 gap-3 rounded-lg border border-slate-100 bg-slate-50/80 p-3 text-xs sm:grid-cols-3 lg:grid-cols-6">
              <div>
                <p className="text-[11px] text-slate-500">Assigned Driver</p>
                <p className="mt-0.5 font-semibold text-slate-900">
                  {assignedDriver?.hasAssignedDriver
                    ? `${assignedDriver.fullName} (${assignedDriver.driverCode})`
                    : "Unassigned Driver"}
                </p>
              </div>
              <div>
                <p className="text-[11px] text-slate-500">Truck &amp; Reg #</p>
                <p className="mt-0.5 font-semibold text-slate-900">
                  {selectedTruck.truckCode} · {selectedTruck.registrationNumber}
                </p>
              </div>
              <div>
                <p className="text-[11px] text-slate-500">Vehicle Type</p>
                <p className="mt-0.5 font-semibold text-slate-900">
                  {selectedTruck.truckType}
                </p>
              </div>
              <div>
                <p className="text-[11px] text-slate-500">Max Weight Cap.</p>
                <p className="mt-0.5 font-semibold text-slate-900">
                  {selectedTruck.maxWeightCapacityKg.toLocaleString()} kg
                </p>
              </div>
              <div>
                <p className="text-[11px] text-slate-500">Max Volume Cap.</p>
                <p className="mt-0.5 font-semibold text-slate-900">
                  {selectedTruckVolumeM3 !== null
                    ? `${selectedTruckVolumeM3.toFixed(2)} m³`
                    : "N/A"}
                </p>
              </div>
              <div>
                <p className="text-[11px] text-slate-500">Assigned Route</p>
                {primaryActiveRoute ? (
                  <div className="mt-0.5 flex flex-wrap items-center gap-1.5">
                    <span className="font-semibold text-slate-900">
                      {primaryActiveRoute.routeCode}
                    </span>
                    <RouteStatusBadge status={primaryActiveRoute.status} />
                  </div>
                ) : (
                  <p className="mt-0.5 font-medium text-slate-500">
                    No active route
                  </p>
                )}
              </div>
            </div>
          </div>
        )}
      </section>

      {/* Banners */}
      {bannerMessage && (
        <div
          role="status"
          className="flex items-center justify-between gap-3 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800"
        >
          <span className="flex items-center gap-2">
            <CheckCircle2 className="h-4 w-4 shrink-0" />
            {bannerMessage}
          </span>
          <button
            type="button"
            onClick={() => setBannerMessage("")}
            className="text-xs font-medium text-emerald-700 hover:underline"
          >
            Dismiss
          </button>
        </div>
      )}

      {actionError && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          <span className="flex items-center gap-2">
            <AlertCircle className="h-4 w-4 shrink-0" />
            {actionError}
          </span>
          <button
            type="button"
            onClick={() => setActionError("")}
            className="text-xs font-medium text-red-700 hover:underline"
          >
            Dismiss
          </button>
        </div>
      )}

      {/* Main Content */}
      {loadingInitial ? (
        <div className="flex min-h-48 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500 shadow-sm">
          <Loader2 className="h-5 w-5 animate-spin text-blue-600" />
          Loading assigned routes...
        </div>
      ) : initialError ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-8 w-8 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-900">
            Could not load driver dashboard
          </p>
          <p className="mt-1 max-w-md text-xs text-red-700">{initialError}</p>
          <button
            type="button"
            onClick={handleRetryInitial}
            className="mt-4 inline-flex min-h-[44px] items-center gap-1.5 rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700"
          >
            <RefreshCw className="h-4 w-4" />
            Retry
          </button>
        </div>
      ) : !selectedTruck ? (
        <div className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-white px-6 text-center">
          <TruckIcon className="h-8 w-8 text-slate-400" />
          <p className="mt-2 text-sm font-medium text-slate-700">
            No trucks available
          </p>
          <p className="mt-1 text-xs text-slate-500">
            Add a truck in Truck Management and assign a route in Fleet &amp;
            Routes first.
          </p>
        </div>
      ) : visibleRoutes.length === 0 ? (
        <div className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-white px-6 text-center">
          <MapPin className="h-8 w-8 text-slate-400" />
          <p className="mt-2 text-sm font-medium text-slate-700">
            {viewMode === "active"
              ? `No active routes assigned to ${selectedTruck.truckCode}`
              : `No completed routes recorded for ${selectedTruck.truckCode}`}
          </p>
          <p className="mt-1 max-w-md text-xs text-slate-500">
            {viewMode === "active"
              ? "Select another truck above or check Completed History to review past deliveries for this truck."
              : "Switch back to Active Routes to manage upcoming or in-progress stops."}
          </p>
        </div>
      ) : (
        <>
          {/* Completed History Table */}
          {viewMode === "completed" && (
            <section className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
              <h2 className="mb-3 text-sm font-semibold text-slate-900">
                Completed Route History — {selectedTruck.truckCode}
              </h2>
              <div className="overflow-x-auto rounded-lg border border-slate-200">
                <table className="w-full text-left text-xs">
                  <thead className="bg-slate-50 text-slate-500">
                    <tr>
                      <th className="px-3 py-2 font-medium">Route</th>
                      <th className="px-3 py-2 font-medium">Truck</th>
                      <th className="px-3 py-2 font-medium">Status</th>
                      <th className="px-3 py-2 font-medium">Stops</th>
                      <th className="px-3 py-2 font-medium">Parcels</th>
                      <th className="px-3 py-2 font-medium">Completed At</th>
                      <th className="px-3 py-2 text-right font-medium">Details</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {truckCompletedRoutes.map((r) => {
                      const isSelected = r.id === activeRouteId;
                      return (
                        <tr
                          key={r.id}
                          className={isSelected ? "bg-blue-50/60" : "hover:bg-slate-50"}
                        >
                          <td className="px-3 py-2.5 font-medium text-slate-900">
                            {r.routeCode} · {r.routeName}
                          </td>
                          <td className="px-3 py-2.5 text-slate-700">
                            {r.truck.truckCode}
                          </td>
                          <td className="px-3 py-2.5">
                            <RouteStatusBadge status={r.status} />
                          </td>
                          <td className="px-3 py-2.5 text-slate-700">
                            {r.stopCount}
                          </td>
                          <td className="px-3 py-2.5 text-slate-700">
                            {r.parcelCount}
                          </td>
                          <td className="px-3 py-2.5 text-slate-600">
                            {formatDateTime(r.updatedAt) ?? "N/A"}
                          </td>
                          <td className="px-3 py-2.5 text-right">
                            <button
                              type="button"
                              onClick={() => handleSelectRoute(r.id)}
                              className="rounded border border-slate-200 bg-white px-2.5 py-1 text-xs font-medium text-blue-700 hover:bg-blue-50"
                            >
                              {isSelected ? "Viewing" : "Inspect"}
                            </button>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </section>
          )}

          {/* Active Route Selector (if multiple active routes exist) */}
          {viewMode === "active" && visibleRoutes.length > 1 && (
            <div className="flex flex-wrap gap-2">
              {visibleRoutes.map((r) => {
                const isSelected = r.id === activeRouteId;
                return (
                  <button
                    key={r.id}
                    type="button"
                    onClick={() => handleSelectRoute(r.id)}
                    className={`min-h-[40px] rounded-lg border px-3 py-1.5 text-left text-xs font-medium transition-colors ${
                      isSelected
                        ? "border-blue-600 bg-blue-50 text-blue-800"
                        : "border-slate-200 bg-white text-slate-700 hover:bg-slate-50"
                    }`}
                  >
                    {r.routeCode} · {r.routeName}
                  </button>
                );
              })}
            </div>
          )}

          {/* Selected Route Detail */}
          {detailLoading && !displayedDetail ? (
            <div className="flex min-h-48 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500 shadow-sm">
              <Loader2 className="h-5 w-5 animate-spin text-blue-600" />
              Loading route stops and parcels...
            </div>
          ) : detailError && !displayedDetail ? (
            <div
              role="alert"
              className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
            >
              <AlertCircle className="h-8 w-8 text-red-500" />
              <p className="mt-2 text-sm font-medium text-red-900">
                Could not load route details
              </p>
              <p className="mt-1 max-w-md text-xs text-red-700">
                {detailError}
              </p>
              <button
                type="button"
                onClick={handleRetryDetail}
                className="mt-4 inline-flex min-h-[44px] items-center gap-1.5 rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700"
              >
                <RefreshCw className="h-4 w-4" />
                Retry
              </button>
            </div>
          ) : displayedDetail ? (
            <div className="space-y-5">
              {/* Prominent Route Overview & Progress */}
              <section className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div>
                    <div className="flex flex-wrap items-center gap-2">
                      <h2 className="text-lg font-semibold text-slate-900">
                        {displayedDetail.routeCode} — {displayedDetail.routeName}
                      </h2>
                      <RouteStatusBadge status={displayedDetail.status} />
                    </div>
                    <p className="mt-1 text-xs text-slate-500">
                      Dispatch Hub →{" "}
                      {orderedStops.length > 0
                        ? orderedStops.map((s) => `#${s.sequenceNumber} ${s.destination}`).join(" → ")
                        : "No stops defined"}
                    </p>
                  </div>
                  <div className="text-left text-xs text-slate-500 sm:text-right">
                    <p className="font-medium text-slate-800">
                      {displayedDetail.truck.truckCode} ·{" "}
                      {displayedDetail.truck.registrationNumber}
                    </p>
                    <p>
                      Next ETA:{" "}
                      {routeProgress.nextEta
                        ? formatDateTime(routeProgress.nextEta)
                        : "N/A"}
                    </p>
                  </div>
                </div>

                {/* Progress Bar */}
                <div className="mt-4">
                  <div className="mb-1.5 flex items-center justify-between text-xs">
                    <span className="font-medium text-slate-700">
                      Route Progress ({routeProgress.completedStops} completed
                      {routeProgress.skippedStops > 0
                        ? `, ${routeProgress.skippedStops} skipped`
                        : ""}{" "}
                      of {routeProgress.totalStops} stops)
                    </span>
                    <span className="font-semibold text-blue-700">
                      {routeProgress.completionPct}%
                    </span>
                  </div>
                  <div className="h-2.5 w-full overflow-hidden rounded-full bg-slate-100">
                    <div
                      className="h-full rounded-full bg-blue-600 transition-all duration-300"
                      style={{ width: `${routeProgress.completionPct}%` }}
                    />
                  </div>
                </div>

                <div className="mt-4 grid grid-cols-2 gap-2.5 rounded-lg border border-slate-100 bg-slate-50 p-3 text-xs sm:grid-cols-3 lg:grid-cols-6">
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Starting Hub
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      Dispatch Hub
                    </p>
                  </div>
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Final Destination
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      {routeProgress.finalDestination ?? "N/A"}
                    </p>
                  </div>
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Stops Remaining
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      {routeProgress.remainingStops} / {routeProgress.totalStops}
                    </p>
                  </div>
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Total Parcels
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      {routeProgress.totalParcels}
                    </p>
                  </div>
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Total Loaded Weight
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      {routeProgress.totalLoadWeightKg.toLocaleString()} kg
                    </p>
                  </div>
                  <div>
                    <p className="text-[11px] font-medium uppercase text-slate-500">
                      Remaining Workload
                    </p>
                    <p className="mt-0.5 font-semibold text-slate-900">
                      {routeProgress.remainingWorkloadKg.toLocaleString()} kg (
                      {routeProgress.remainingParcelCount})
                    </p>
                  </div>
                </div>
              </section>

              {/* Visual Route Timeline & Ordered Stops */}
              <section className="space-y-3">
                <h3 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                  Route Timeline &amp; Delivery Stops ({orderedStops.length})
                </h3>

                {orderedStops.length === 0 ? (
                  <div className="rounded-xl border border-dashed border-slate-200 bg-white p-6 text-center text-sm text-slate-500">
                    No stops have been added to this route yet.
                  </div>
                ) : (
                  <div className="relative space-y-4 pl-7 sm:pl-9">
                    <div
                      aria-hidden="true"
                      className="absolute top-3 bottom-3 left-3 w-0.5 bg-slate-200 sm:left-4"
                    />

                    {/* Starting Hub Timeline Node */}
                    <div className="relative">
                      <span
                        aria-hidden="true"
                        className="absolute -left-7 top-2 flex h-6 w-6 items-center justify-center rounded-full border-2 border-slate-300 bg-white text-slate-600 sm:-left-8 sm:h-7 sm:w-7"
                      >
                        <Warehouse className="h-3.5 w-3.5" />
                      </span>
                      <div className="rounded-lg border border-slate-200 bg-slate-50 px-4 py-2.5 text-xs">
                        <span className="font-semibold text-slate-800">
                          Starting Hub — Dispatch Origin
                        </span>
                        <span className="ml-2 text-slate-500">
                          Vehicle {displayedDetail.truck.truckCode} ·{" "}
                          {routeProgress.totalParcels} parcel(s) loaded
                        </span>
                      </div>
                    </div>

                    {orderedStops.map((stop, idx) => {
                      const stopOpen =
                        stop.status === "Pending" || stop.status === "Arrived";
                      const hasPendingPrecedingStop = orderedStops.some(
                        (other) =>
                          other.sequenceNumber < stop.sequenceNumber &&
                          (other.status === "Pending" ||
                            other.status === "Arrived"),
                      );
                      const isNextAvailableStop =
                        routeActive && stopOpen && !hasPendingPrecedingStop;
                      const isFinalStop = idx === orderedStops.length - 1;
                      const canArrive = routeActive && stop.status === "Pending";
                      const canComplete =
                        routeActive && stopOpen && !hasPendingPrecedingStop;
                      const canSkip =
                        routeActive && stopOpen && stop.parcels.length === 0;
                      const skipBlockedByParcels =
                        routeActive && stopOpen && stop.parcels.length > 0;
                      const isArriving = arrivingStopId === stop.id;
                      const expanded = isStopExpanded(stop, isNextAvailableStop);

                      return (
                        <div key={stop.id} className="relative">
                          <span
                            aria-hidden="true"
                            className={`absolute -left-7 top-4 flex h-6 w-6 items-center justify-center rounded-full border-2 text-xs font-bold sm:-left-8 sm:h-7 sm:w-7 ${
                              stop.status === "Completed"
                                ? "border-emerald-600 bg-emerald-600 text-white"
                                : stop.status === "Skipped"
                                  ? "border-slate-400 bg-slate-200 text-slate-600"
                                  : isNextAvailableStop
                                    ? "border-blue-600 bg-blue-600 text-white ring-4 ring-blue-100"
                                    : "border-slate-300 bg-white text-slate-600"
                            }`}
                          >
                            {stop.status === "Completed" ? (
                              <CheckCircle2 className="h-3.5 w-3.5" />
                            ) : stop.status === "Skipped" ? (
                              <SkipForward className="h-3 w-3" />
                            ) : (
                              stop.sequenceNumber
                            )}
                          </span>

                          <article
                            className={`rounded-xl border bg-white p-4 shadow-sm sm:p-5 ${
                              isNextAvailableStop
                                ? "border-blue-300 ring-1 ring-blue-100"
                                : "border-slate-200"
                            }`}
                          >
                            <div className="flex flex-wrap items-start justify-between gap-2">
                              <div className="min-w-0 flex-1">
                                <div className="flex flex-wrap items-center gap-2">
                                  <span className="inline-flex h-6 min-w-6 items-center justify-center rounded-full bg-slate-900 px-2 text-xs font-semibold text-white">
                                    #{stop.sequenceNumber}
                                  </span>
                                  <h4 className="text-base font-semibold text-slate-900">
                                    {stop.stopName}
                                  </h4>
                                  <RouteStopStatusBadge status={stop.status} />
                                  {isNextAvailableStop && (
                                    <span className="rounded-full bg-blue-50 px-2 py-0.5 text-[11px] font-medium text-blue-700">
                                      Current / Next Stop
                                    </span>
                                  )}
                                  {isFinalStop && (
                                    <span className="inline-flex items-center gap-1 rounded-full bg-slate-100 px-2 py-0.5 text-[11px] font-medium text-slate-700">
                                      <Flag className="h-3 w-3" />
                                      Final Destination
                                    </span>
                                  )}
                                </div>
                                <p className="mt-1 text-sm font-medium text-slate-700">
                                  {stop.destination}
                                </p>
                                {stop.address && (
                                  <p className="mt-0.5 text-xs text-slate-500">
                                    {stop.address}
                                  </p>
                                )}
                                <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-slate-500">
                                  <span>
                                    Parcels: {stop.parcelCount} ({stop.assignedWeight.toLocaleString()} kg)
                                  </span>
                                  {stop.estimatedArrival && (
                                    <span className="inline-flex items-center gap-1">
                                      <Clock className="h-3.5 w-3.5" />
                                      ETA: {formatDateTime(stop.estimatedArrival)}
                                    </span>
                                  )}
                                  {stop.actualArrival && (
                                    <span className="inline-flex items-center gap-1">
                                      <Clock className="h-3.5 w-3.5" />
                                      Arrived: {formatDateTime(stop.actualArrival)}
                                    </span>
                                  )}
                                </div>
                              </div>
                            </div>

                            {/* Mobile-first Stop Action Buttons (hidden for Completed/Skipped stops) */}
                            {routeActive && stopOpen && (
                              <div className="mt-4 space-y-2 border-t border-slate-100 pt-3">
                                <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
                                  {canArrive && (
                                    <button
                                      type="button"
                                      onClick={() => void handleMarkArrived(stop)}
                                      disabled={isArriving || confirmBusy}
                                      className="inline-flex min-h-[44px] items-center justify-center gap-1.5 rounded-lg border border-blue-200 bg-blue-50 px-3 py-2 text-sm font-medium text-blue-700 hover:bg-blue-100 disabled:opacity-60"
                                    >
                                      {isArriving ? (
                                        <Loader2 className="h-4 w-4 animate-spin" />
                                      ) : (
                                        <MapPin className="h-4 w-4" />
                                      )}
                                      {isArriving ? "Updating..." : "Mark Arrived"}
                                    </button>
                                  )}

                                  <button
                                    type="button"
                                    onClick={() =>
                                      canComplete &&
                                      askConfirmStopAction(stop, "Completed")
                                    }
                                    disabled={!canComplete || isArriving || confirmBusy}
                                    title={
                                      hasPendingPrecedingStop
                                        ? "Complete or skip preceding stops first."
                                        : "Complete this stop"
                                    }
                                    className="inline-flex min-h-[44px] items-center justify-center gap-1.5 rounded-lg bg-emerald-600 px-3 py-2 text-sm font-medium text-white hover:bg-emerald-700 disabled:cursor-not-allowed disabled:opacity-50"
                                  >
                                    <CheckCircle2 className="h-4 w-4" />
                                    Complete Stop
                                  </button>

                                  <button
                                    type="button"
                                    onClick={() =>
                                      canSkip &&
                                      askConfirmStopAction(stop, "Skipped")
                                    }
                                    disabled={!canSkip || isArriving || confirmBusy}
                                    title={
                                      skipBlockedByParcels
                                        ? "Remove or reassign assigned parcels in Fleet & Routes before skipping this stop."
                                        : "Skip this stop"
                                    }
                                    className="inline-flex min-h-[44px] items-center justify-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:bg-slate-50 disabled:text-slate-400"
                                  >
                                    <SkipForward className="h-4 w-4" />
                                    Skip Stop
                                  </button>
                                </div>

                                {skipBlockedByParcels && (
                                  <p className="text-xs text-slate-500">
                                    Skip Stop is disabled while{" "}
                                    {stop.parcels.length}{" "}
                                    {stop.parcels.length === 1
                                      ? "parcel is"
                                      : "parcels are"}{" "}
                                    assigned to this stop. Report an exception on
                                    undeliverable parcels or ask dispatch to
                                    reassign them in Fleet &amp; Routes.
                                  </p>
                                )}
                              </div>
                            )}

                            {/* Expandable Parcels Assigned to This Stop */}
                            <div className="mt-4 border-t border-slate-100 pt-3">
                              <button
                                type="button"
                                onClick={() =>
                                  toggleStopExpanded(stop.id, expanded)
                                }
                                className="flex w-full items-center justify-between text-left text-xs font-medium text-slate-700 hover:text-slate-900"
                              >
                                <span className="inline-flex items-center gap-1.5">
                                  {expanded ? (
                                    <ChevronDown className="h-4 w-4 text-slate-400" />
                                  ) : (
                                    <ChevronRight className="h-4 w-4 text-slate-400" />
                                  )}
                                  <Package className="h-3.5 w-3.5 text-blue-600" />
                                  Parcels ({stop.parcelCount})
                                </span>
                                <span className="text-slate-500">
                                  {stop.assignedWeight.toLocaleString()} kg
                                </span>
                              </button>

                              {expanded && (
                                <div className="mt-2.5">
                                  {stop.parcels.length === 0 ? (
                                    <p className="rounded-lg border border-dashed border-slate-200 bg-slate-50 px-3 py-2.5 text-xs text-slate-500">
                                      No parcels assigned to this stop.
                                    </p>
                                  ) : (
                                    <ul className="space-y-2">
                                      {stop.parcels.map((p) => {
                                        const canReportException =
                                          routeActive &&
                                          stopOpen &&
                                          p.status !== "Delivered";
                                        const dims = parcelLookup.get(p.parcelId);
                                        return (
                                          <li
                                            key={p.parcelId}
                                            className="flex flex-col gap-2 rounded-lg border border-slate-200 bg-slate-50/70 p-3 sm:flex-row sm:items-center sm:justify-between"
                                          >
                                            <div className="min-w-0 space-y-1">
                                              <div className="flex flex-wrap items-center gap-2">
                                                <span className="text-sm font-semibold text-slate-900">
                                                  {p.trackingNumber}
                                                </span>
                                                <StatusBadge status={p.status} />
                                                {p.fragile && (
                                                  <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[11px] font-medium text-amber-800">
                                                    Fragile
                                                  </span>
                                                )}
                                              </div>
                                              <p className="text-xs text-slate-600">
                                                Destination: {p.destination} · Weight: {p.weight} kg
                                              </p>
                                              <p className="text-[11px] text-slate-500">
                                                Dimensions:{" "}
                                                {dims
                                                  ? formatDimensionsM(
                                                      dims.lengthM,
                                                      dims.widthM,
                                                      dims.heightM,
                                                    )
                                                  : "N/A"}{" "}
                                                · Volume:{" "}
                                                {dims && dims.volumeM3 !== null && dims.volumeM3 > 0
                                                  ? `${dims.volumeM3.toFixed(4)} m³`
                                                  : "N/A"}
                                              </p>
                                            </div>

                                            {canReportException && (
                                              <button
                                                type="button"
                                                onClick={() =>
                                                  openExceptionModal(stop, p)
                                                }
                                                className="inline-flex min-h-[40px] shrink-0 items-center justify-center gap-1.5 rounded-lg border border-amber-300 bg-amber-50 px-3 py-1.5 text-xs font-medium text-amber-800 hover:bg-amber-100"
                                              >
                                                <AlertTriangle className="h-3.5 w-3.5" />
                                                Report Exception
                                              </button>
                                            )}
                                          </li>
                                        );
                                      })}
                                    </ul>
                                  )}
                                </div>
                              )}
                            </div>
                          </article>
                        </div>
                      );
                    })}
                  </div>
                )}
              </section>
            </div>
          ) : null}
        </>
      )}

      {/* Confirmation Modal for Complete / Skip Stop */}
      {confirmAction && (
        <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !confirmBusy && setConfirmAction(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label={`Confirm ${confirmAction.targetStatus.toLowerCase()} stop`}
            className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">
              {confirmAction.targetStatus === "Completed"
                ? `Complete Stop #${confirmAction.stop.sequenceNumber}?`
                : `Skip Stop #${confirmAction.stop.sequenceNumber}?`}
            </h2>
            <p className="mt-2 text-sm text-slate-600">
              {confirmAction.targetStatus === "Completed"
                ? `Stop "${confirmAction.stop.stopName}" will be marked Completed. Eligible assigned parcels will transition to Delivered (parcels marked Exception will remain Exception).`
                : `Stop "${confirmAction.stop.stopName}" will be marked Skipped. If this route is In Progress, an operational alert will notify dispatchers and supervisors.`}
            </p>
            {confirmError && (
              <p
                role="alert"
                className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-700"
              >
                {confirmError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setConfirmAction(null)}
                disabled={confirmBusy}
                className="min-h-[44px] rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => void executeConfirmedStopAction()}
                disabled={confirmBusy}
                className={`min-h-[44px] rounded-lg px-4 py-2 text-sm font-medium text-white disabled:opacity-60 ${
                  confirmAction.targetStatus === "Completed"
                    ? "bg-emerald-600 hover:bg-emerald-700"
                    : "bg-slate-800 hover:bg-slate-900"
                }`}
              >
                {confirmBusy
                  ? "Updating..."
                  : confirmAction.targetStatus === "Completed"
                    ? "Confirm Complete"
                    : "Confirm Skip"}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Report Delivery Exception Modal */}
      {exceptionTarget && (
        <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !exceptionBusy && setExceptionTarget(null)}
            aria-hidden="true"
          />
          <div
            role="dialog"
            aria-modal="true"
            aria-label="Report delivery exception"
            className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
          >
            <div className="flex items-start justify-between gap-2">
              <div>
                <h2 className="text-base font-semibold text-slate-900">
                  Report Delivery Exception
                </h2>
                <p className="mt-1 text-xs text-slate-500">
                  Parcel{" "}
                  <span className="font-medium text-slate-800">
                    {exceptionTarget.parcel.trackingNumber}
                  </span>{" "}
                  at stop{" "}
                  <span className="font-medium text-slate-800">
                    {exceptionTarget.stop.stopName}
                  </span>
                  . Marks parcel as Exception and alerts dispatch.
                </p>
              </div>
              <button
                type="button"
                onClick={() => !exceptionBusy && setExceptionTarget(null)}
                className="rounded-md p-1.5 text-slate-400 hover:bg-slate-100 hover:text-slate-600"
                aria-label="Close delivery exception dialog"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="mt-4 space-y-3">
              <label className="block">
                <span className="mb-1 block text-xs font-medium text-slate-700">
                  Exception Reason <span className="text-red-600">*</span>
                </span>
                <textarea
                  rows={3}
                  maxLength={1000}
                  value={exceptionReason}
                  onChange={(e) => setExceptionReason(e.target.value)}
                  placeholder="e.g. Recipient unavailable at delivery gate"
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
                />
              </label>

              <label className="block">
                <span className="mb-1 block text-xs font-medium text-slate-700">
                  Driver Name (optional)
                </span>
                <input
                  type="text"
                  maxLength={100}
                  value={exceptionDriverName}
                  onChange={(e) => setExceptionDriverName(e.target.value)}
                  placeholder="e.g. Alex Kumar"
                  className="min-h-[44px] w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
                />
              </label>
            </div>

            {exceptionError && (
              <p
                role="alert"
                className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-700"
              >
                {exceptionError}
              </p>
            )}

            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setExceptionTarget(null)}
                disabled={exceptionBusy}
                className="min-h-[44px] rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => void submitDeliveryException()}
                disabled={exceptionBusy}
                className="min-h-[44px] rounded-lg bg-amber-600 px-4 py-2 text-sm font-medium text-white hover:bg-amber-700 disabled:cursor-not-allowed disabled:opacity-60"
              >
                {exceptionBusy ? "Reporting..." : "Report Exception"}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
