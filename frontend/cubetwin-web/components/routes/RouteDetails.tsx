"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  Clock,
  Loader2,
  MapPin,
  Package,
  Pencil,
  Plus,
  Trash2,
  Truck as TruckIcon,
  X,
} from "lucide-react";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import { getParcels } from "@/lib/api/parcels";
import {
  getActiveTruckParcels,
  getAssignableParcelsForRoute,
} from "@/lib/utils/route-parcels";
import {
  addRouteStop,
  assignParcelToStop,
  deleteRouteStop,
  getRoute,
  reportDeliveryException,
  unassignParcelFromStop,
  updateRouteStop,
} from "@/lib/api/routes";
import type { Parcel } from "@/lib/types/parcel";
import {
  isActiveRouteStatus,
  type RouteDetail,
  type RouteStop,
  type RouteStopParcel,
  type RouteSummary,
  type UpdateRouteStopInput,
} from "@/lib/types/route";
import StatusBadge from "@/components/parcels/StatusBadge";
import TruckCapacityBar from "@/components/trucks/TruckCapacityBar";
import TruckStatusBadge from "@/components/trucks/TruckStatusBadge";
import {
  RouteStatusBadge,
  RouteStopStatusBadge,
} from "@/components/routes/RouteStatusBadge";
import RouteStopForm from "@/components/routes/RouteStopForm";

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

function kg(value: number) {
  return `${value.toLocaleString()} kg`;
}

type RouteDetailsProps = {
  routeId: string;
  refreshKey: number;
  canManage?: boolean;
  onClose: () => void;
  onEditRoute: (route: RouteSummary) => void;
  onRouteChanged: () => void;
};

export default function RouteDetails({
  routeId,
  refreshKey,
  canManage = true,
  onClose,
  onEditRoute,
  onRouteChanged,
}: RouteDetailsProps) {
  const [route, setRoute] = useState<RouteDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");

  const [parcels, setParcels] = useState<Parcel[]>([]);
  const [parcelsLoading, setParcelsLoading] = useState(true);
  const [parcelsError, setParcelsError] = useState("");

  const [bannerMessage, setBannerMessage] = useState("");
  const bannerTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  // Stop form state
  const [stopFormOpen, setStopFormOpen] = useState(false);
  const [editingStop, setEditingStop] = useState<RouteStop | null>(null);

  // Delete stop confirmation state
  const [deletingStop, setDeletingStop] = useState<RouteStop | null>(null);
  const [deletingStopBusy, setDeletingStopBusy] = useState(false);
  const [deleteStopError, setDeleteStopError] = useState("");

  // Per-stop parcel assignment state
  const [selectedParcels, setSelectedParcels] = useState<Record<string, string>>({});
  const [assigningStopId, setAssigningStopId] = useState<string | null>(null);
  const [assignErrors, setAssignErrors] = useState<Record<string, string>>({});

  // Remove parcel confirmation state
  const [removingParcel, setRemovingParcel] = useState<{
    stop: RouteStop;
    parcel: RouteStopParcel;
  } | null>(null);
  const [removingParcelBusy, setRemovingParcelBusy] = useState(false);
  const [removeParcelError, setRemoveParcelError] = useState("");

  // Driver delivery exception modal state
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

  const fetchRouteDetail = useCallback(async () => {
    try {
      const data = await getRoute(routeId);
      setRoute(data);
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load route details."));
    } finally {
      setLoading(false);
    }
  }, [routeId]);

  const fetchParcelsList = useCallback(async () => {
    setParcelsLoading(true);
    setParcelsError("");
    try {
      setParcels(await getParcels());
    } catch (error) {
      setParcelsError(errorText(error, "Could not load parcels."));
    } finally {
      setParcelsLoading(false);
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    getRoute(routeId)
      .then((data) => {
        if (!cancelled) {
          setRoute(data);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(errorText(error, "Could not load route details."));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [routeId, refreshKey]);

  useEffect(() => {
    let cancelled = false;
    getParcels()
      .then((data) => {
        if (!cancelled) {
          setParcels(data);
          setParcelsError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setParcelsError(errorText(error, "Could not load parcels."));
        }
      })
      .finally(() => {
        if (!cancelled) setParcelsLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const routeActive = route ? isActiveRouteStatus(route.status) : false;
  const orderedStops = route
    ? [...route.stops].sort((a, b) => a.sequenceNumber - b.sequenceNumber)
    : [];
  // Parcel.truckId is a foreign key to Truck.truckCode (e.g. "TRK-104"),
  // while Route.truckId is the truck's GUID (Route.truck.id).
  const routeTruckCode = route?.truck.truckCode.toUpperCase() ?? null;
  const truckParcels = getActiveTruckParcels(parcels, routeTruckCode);
  // Collect all parcel IDs already assigned to any stop in the currently opened route.
  const assignedParcelIdsInRoute = new Set(
    orderedStops.flatMap((s) => s.parcels.map((p) => p.parcelId)),
  );
  const assignableParcels = getAssignableParcelsForRoute(
    parcels,
    routeTruckCode,
    assignedParcelIdsInRoute,
  );
  const nextSequenceNumber =
    orderedStops.length > 0
      ? Math.max(...orderedStops.map((s) => s.sequenceNumber)) + 1
      : 1;

  function openAddStop() {
    setEditingStop(null);
    setStopFormOpen(true);
  }

  function openEditStop(stop: RouteStop) {
    setEditingStop(stop);
    setStopFormOpen(true);
  }

  function closeStopForm() {
    setStopFormOpen(false);
    setEditingStop(null);
  }

  async function saveStop(input: UpdateRouteStopInput) {
    if (!route) return;
    if (editingStop) {
      await updateRouteStop(route.id, editingStop.id, input);
      showBanner(`Stop "${input.stopName}" updated.`);
    } else {
      await addRouteStop(route.id, input);
      showBanner(`Stop "${input.stopName}" added.`);
    }
    closeStopForm();
    await Promise.all([fetchRouteDetail(), fetchParcelsList()]);
    emitNotificationsUpdated();
    onRouteChanged();
  }

  function openExceptionModal(stop: RouteStop, parcel: RouteStopParcel) {
    setExceptionTarget({ stop, parcel });
    setExceptionReason("");
    setExceptionDriverName("");
    setExceptionError("");
  }

  async function submitDeliveryException() {
    if (!route || !exceptionTarget || exceptionBusy) return;
    const trimmedReason = exceptionReason.trim();
    if (!trimmedReason) {
      setExceptionError("Reason is required when reporting a delivery exception.");
      return;
    }

    setExceptionBusy(true);
    setExceptionError("");
    try {
      const alert = await reportDeliveryException(
        route.id,
        exceptionTarget.stop.id,
        exceptionTarget.parcel.parcelId,
        {
          reason: trimmedReason,
          actorDisplayName: exceptionDriverName.trim() || undefined,
        },
      );
      showBanner(
        `Delivery exception reported for ${exceptionTarget.parcel.trackingNumber} (Alert ${alert.alertCode}).`,
      );
      setExceptionTarget(null);
      await Promise.all([fetchRouteDetail(), fetchParcelsList()]);
      emitNotificationsUpdated();
      onRouteChanged();
    } catch (error) {
      setExceptionError(
        errorText(error, "Could not report delivery exception."),
      );
    } finally {
      setExceptionBusy(false);
    }
  }

  function askDeleteStop(stop: RouteStop) {
    setDeleteStopError("");
    setDeletingStop(stop);
  }

  async function confirmDeleteStop() {
    if (!route || !deletingStop || deletingStopBusy) return;
    setDeletingStopBusy(true);
    setDeleteStopError("");
    try {
      await deleteRouteStop(route.id, deletingStop.id);
      showBanner(`Stop "${deletingStop.stopName}" removed.`);
      setDeletingStop(null);
      await fetchRouteDetail();
      onRouteChanged();
    } catch (error) {
      setDeleteStopError(errorText(error, "Could not delete the stop."));
    } finally {
      setDeletingStopBusy(false);
    }
  }

  async function handleAssignParcel(stop: RouteStop) {
    if (!route || assigningStopId) return;
    const parcelId = selectedParcels[stop.id];
    if (!parcelId) return;

    setAssigningStopId(stop.id);
    setAssignErrors((prev) => ({ ...prev, [stop.id]: "" }));
    try {
      const assigned = await assignParcelToStop(route.id, stop.id, parcelId);
      setSelectedParcels((prev) => {
        const next: Record<string, string> = {};
        for (const [sid, pid] of Object.entries(prev)) {
          next[sid] = sid === stop.id || pid === parcelId ? "" : pid;
        }
        return next;
      });
      showBanner(
        `Parcel ${assigned.trackingNumber} assigned to "${stop.stopName}".`,
      );
      await fetchRouteDetail();
      onRouteChanged();
    } catch (error) {
      setAssignErrors((prev) => ({
        ...prev,
        [stop.id]: errorText(error, "Could not assign parcel to stop."),
      }));
    } finally {
      setAssigningStopId(null);
    }
  }

  function askRemoveParcel(stop: RouteStop, parcel: RouteStopParcel) {
    setRemoveParcelError("");
    setRemovingParcel({ stop, parcel });
  }

  async function confirmRemoveParcel() {
    if (!route || !removingParcel || removingParcelBusy) return;
    setRemovingParcelBusy(true);
    setRemoveParcelError("");
    try {
      await unassignParcelFromStop(
        route.id,
        removingParcel.stop.id,
        removingParcel.parcel.parcelId,
      );
      showBanner(
        `Parcel ${removingParcel.parcel.trackingNumber} removed from "${removingParcel.stop.stopName}".`,
      );
      setRemovingParcel(null);
      await fetchRouteDetail();
      onRouteChanged();
    } catch (error) {
      setRemoveParcelError(
        errorText(error, "Could not remove parcel assignment."),
      );
    } finally {
      setRemovingParcelBusy(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex justify-end">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={onClose}
        aria-hidden="true"
      />
      <aside
        role="dialog"
        aria-modal="true"
        aria-label="Route details"
        className="relative h-full w-full max-w-3xl overflow-y-auto bg-white p-6 shadow-xl"
      >
        <div className="mb-5 flex items-start justify-between gap-4">
          <div className="min-w-0">
            <p className="text-xs text-slate-500">Route details</p>
            {route ? (
              <>
                <div className="mt-0.5 flex flex-wrap items-center gap-2.5">
                  <h2 className="text-lg font-semibold text-slate-900">
                    {route.routeCode}
                  </h2>
                  <RouteStatusBadge status={route.status} />
                </div>
                <p className="mt-0.5 text-sm text-slate-600">{route.routeName}</p>
              </>
            ) : (
              <h2 className="mt-0.5 text-lg font-semibold text-slate-900">
                Loading route...
              </h2>
            )}
          </div>
          <div className="flex items-center gap-2">
            {canManage && route && routeActive && (
              <button
                type="button"
                onClick={() => onEditRoute(route)}
                className="inline-flex items-center gap-1.5 rounded-lg border border-slate-300 px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50"
              >
                <Pencil className="h-3.5 w-3.5" />
                Edit Route
              </button>
            )}
            <button
              type="button"
              onClick={onClose}
              className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
              aria-label="Close details"
            >
              <X className="h-5 w-5" />
            </button>
          </div>
        </div>

        {bannerMessage && (
          <div
            role="status"
            className="mb-4 flex items-center gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-3.5 py-2.5 text-sm text-emerald-800"
          >
            <CheckCircle2 className="h-4 w-4 shrink-0" />
            {bannerMessage}
          </div>
        )}

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading route details...
          </div>
        ) : loadError || !route ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">
              Could not load route details
            </p>
            <p className="mt-1 text-sm text-red-700">
              {loadError || "Route not found."}
            </p>
            <button
              type="button"
              onClick={() => {
                setLoading(true);
                fetchRouteDetail();
              }}
              className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
            >
              Try again
            </button>
          </div>
        ) : (
          <div className="space-y-6">
            {/* Summary metrics */}
            <section className="grid grid-cols-2 gap-3 sm:grid-cols-4">
              <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-3.5">
                <p className="text-xs text-slate-500">Total Stops</p>
                <p className="mt-1 text-lg font-semibold text-slate-900">
                  {route.stopCount}
                </p>
              </div>
              <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-3.5">
                <p className="text-xs text-slate-500">Total Parcels</p>
                <p className="mt-1 text-lg font-semibold text-slate-900">
                  {route.parcelCount}
                </p>
              </div>
              <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-3.5">
                <p className="text-xs text-slate-500">Route Assigned Weight</p>
                <p className="mt-1 text-lg font-semibold text-slate-900">
                  {kg(route.assignedWeight)}
                </p>
              </div>
              <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-3.5">
                <p className="text-xs text-slate-500">Route Remaining Weight</p>
                <p className="mt-1 text-lg font-semibold text-slate-900">
                  {kg(route.remainingWeight)}
                </p>
              </div>
            </section>

            {/* Assigned Truck & Capacity */}
            <section className="rounded-xl border border-slate-200 bg-slate-50/70 p-4 space-y-4">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex items-center gap-2">
                  <div className="rounded-lg bg-blue-50 p-2 text-blue-600">
                    <TruckIcon className="h-4 w-4" />
                  </div>
                  <div>
                    <p className="text-xs text-slate-500">Assigned Truck</p>
                    <p className="text-sm font-semibold text-slate-900">
                      {route.truck.truckCode}{" "}
                      <span className="font-normal text-slate-500">
                        ({route.truck.registrationNumber}) · {route.truck.truckType}
                      </span>
                    </p>
                  </div>
                </div>
                <TruckStatusBadge status={route.truck.status} />
              </div>

              <div className="space-y-1.5">
                <p className="text-xs font-medium text-slate-500">
                  Route Assigned Weight vs. Truck Capacity
                </p>
                <TruckCapacityBar
                  assignedWeight={route.assignedWeight}
                  maxWeightCapacity={route.truck.maxWeightCapacity}
                  remainingWeight={route.remainingWeight}
                />
              </div>
            </section>

            {/* Stops & Parcel Assignments */}
            <section>
              <div className="mb-3 flex items-center justify-between gap-2">
                <div>
                  <h3 className="text-sm font-semibold text-slate-900">
                    Route Stops
                  </h3>
                  <p className="text-xs text-slate-500">
                    Ordered by stop sequence number.
                  </p>
                </div>
                {canManage && routeActive && (
                  <button
                    type="button"
                    onClick={openAddStop}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-blue-700"
                  >
                    <Plus className="h-3.5 w-3.5" />
                    Add Stop
                  </button>
                )}
              </div>

              {orderedStops.length === 0 ? (
                <div className="flex min-h-36 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-slate-50 px-6 py-6 text-center">
                  <MapPin className="h-5 w-5 text-slate-400" />
                  <p className="mt-2 text-sm font-medium text-slate-700">
                    No stops added yet
                  </p>
                  <p className="mt-1 text-xs text-slate-500">
                    {routeActive
                      ? "Add delivery stops to organize destinations and assign parcels."
                      : "This route has no recorded stops."}
                  </p>
                  {canManage && routeActive && (
                    <button
                      type="button"
                      onClick={openAddStop}
                      className="mt-3 inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-blue-700"
                    >
                      <Plus className="h-3.5 w-3.5" />
                      Add First Stop
                    </button>
                  )}
                </div>
              ) : (
                <div className="space-y-4">
                  {orderedStops.map((stop) => {
                    const stopOpen =
                      stop.status === "Pending" || stop.status === "Arrived";
                    const hasPendingPrecedingStop = orderedStops.some(
                      (other) =>
                        other.sequenceNumber < stop.sequenceNumber &&
                        (other.status === "Pending" || other.status === "Arrived"),
                    );
                    const isNextAvailableStop =
                      routeActive && stopOpen && !hasPendingPrecedingStop;
                    const canEditStop = canManage && routeActive && stopOpen;
                    const canDeleteStop =
                      canManage &&
                      route.status === "Planned" &&
                      stop.status !== "Arrived" &&
                      stop.status !== "Completed";
                    const canAssignParcel = routeActive && stopOpen;
                    const canRemoveParcel =
                      routeActive && stop.status !== "Completed";

                    const rawSelectedParcelId = selectedParcels[stop.id] ?? "";
                    const selectedParcelId = assignableParcels.some(
                      (p) => p.id === rawSelectedParcelId,
                    )
                      ? rawSelectedParcelId
                      : "";
                    const stopAssignError = assignErrors[stop.id] ?? "";
                    const isAssigningThisStop = assigningStopId === stop.id;

                    return (
                      <div
                        key={stop.id}
                        className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm"
                      >
                        <div className="flex flex-wrap items-start justify-between gap-3">
                          <div className="min-w-0 flex-1">
                            <div className="flex flex-wrap items-center gap-2">
                              <span className="inline-flex h-6 min-w-6 items-center justify-center rounded-full bg-slate-900 px-2 text-xs font-semibold text-white">
                                #{stop.sequenceNumber}
                              </span>
                              <h4 className="text-sm font-semibold text-slate-900">
                                {stop.stopName}
                              </h4>
                              <RouteStopStatusBadge status={stop.status} />
                              {isNextAvailableStop && (
                                <span className="rounded-full bg-blue-50 px-2 py-0.5 text-[11px] font-medium text-blue-700">
                                  Next Stop
                                </span>
                              )}
                            </div>
                            <p className="mt-1 text-sm text-slate-700">
                              {stop.destination}
                            </p>
                            {stop.address && (
                              <p className="mt-0.5 text-xs text-slate-500">
                                {stop.address}
                              </p>
                            )}
                            {(stop.estimatedArrival || stop.actualArrival) && (
                              <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-slate-500">
                                {stop.estimatedArrival && (
                                  <span className="inline-flex items-center gap-1">
                                    <Clock className="h-3.5 w-3.5" />
                                    ETA: {formatDateTime(stop.estimatedArrival)}
                                  </span>
                                )}
                                {stop.actualArrival && (
                                  <span className="inline-flex items-center gap-1">
                                    <Clock className="h-3.5 w-3.5" />
                                    Actual: {formatDateTime(stop.actualArrival)}
                                  </span>
                                )}
                              </div>
                            )}
                          </div>

                          <div className="flex items-center gap-1">
                            {canEditStop && (
                              <button
                                type="button"
                                onClick={() => openEditStop(stop)}
                                className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                                aria-label={`Edit stop ${stop.stopName}`}
                              >
                                <Pencil className="h-4 w-4" />
                              </button>
                            )}
                            {canDeleteStop && (
                              <button
                                type="button"
                                onClick={() => askDeleteStop(stop)}
                                className="rounded-md p-1.5 text-slate-500 hover:bg-red-50 hover:text-red-600"
                                aria-label={`Delete stop ${stop.stopName}`}
                              >
                                <Trash2 className="h-4 w-4" />
                              </button>
                            )}
                          </div>
                        </div>

                        {/* Assigned Parcels */}
                        <div className="mt-4 border-t border-slate-100 pt-3">
                          <div className="mb-2 flex items-center justify-between text-xs">
                            <span className="font-medium text-slate-700">
                              Assigned Parcels ({stop.parcelCount})
                            </span>
                            <span className="text-slate-500">
                              {kg(stop.assignedWeight)}
                            </span>
                          </div>

                          {stop.parcels.length === 0 ? (
                            <p className="rounded-lg border border-dashed border-slate-200 bg-slate-50 px-3 py-2 text-xs text-slate-500">
                              No parcels assigned to this stop.
                            </p>
                          ) : (
                            <div className="overflow-x-auto rounded-lg border border-slate-200">
                              <table className="w-full min-w-[440px] text-left text-xs">
                                <thead>
                                  <tr className="border-b border-slate-200 bg-slate-50 text-[11px] uppercase text-slate-500">
                                    <th className="px-3 py-1.5 font-medium">
                                      Tracking #
                                    </th>
                                    <th className="px-3 py-1.5 font-medium">
                                      Destination
                                    </th>
                                    <th className="px-3 py-1.5 font-medium">
                                      Weight
                                    </th>
                                    <th className="px-3 py-1.5 font-medium">
                                      Status
                                    </th>
                                    {(canRemoveParcel ||
                                      (canManage &&
                                        routeActive &&
                                        (stop.status === "Pending" ||
                                          stop.status === "Arrived"))) && (
                                      <th className="px-3 py-1.5 text-right font-medium">
                                        Actions
                                      </th>
                                    )}
                                  </tr>
                                </thead>
                                <tbody className="divide-y divide-slate-100">
                                  {stop.parcels.map((p) => {
                                    const canReportException =
                                      canManage &&
                                      routeActive &&
                                      (stop.status === "Pending" ||
                                        stop.status === "Arrived") &&
                                      p.status !== "Delivered";
                                    return (
                                    <tr
                                      key={p.parcelId}
                                      className="hover:bg-slate-50"
                                    >
                                      <td className="whitespace-nowrap px-3 py-2 font-medium text-slate-900">
                                        {p.trackingNumber}
                                        {p.fragile && (
                                          <span className="ml-1.5 rounded bg-amber-50 px-1.5 py-0.5 text-[10px] text-amber-700">
                                            Fragile
                                          </span>
                                        )}
                                      </td>
                                      <td className="px-3 py-2 text-slate-700">
                                        {p.destination}
                                      </td>
                                      <td className="whitespace-nowrap px-3 py-2 text-slate-700">
                                        {p.weight} kg
                                      </td>
                                      <td className="px-3 py-2">
                                        <StatusBadge status={p.status} />
                                      </td>
                                      {(canRemoveParcel ||
                                        (canManage &&
                                          routeActive &&
                                          (stop.status === "Pending" ||
                                            stop.status === "Arrived"))) && (
                                        <td className="whitespace-nowrap px-3 py-2 text-right">
                                          <div className="inline-flex items-center justify-end gap-1">
                                            {canReportException && (
                                              <button
                                                type="button"
                                                onClick={() =>
                                                  openExceptionModal(stop, p)
                                                }
                                                className="inline-flex items-center gap-1 rounded px-1.5 py-1 text-[11px] font-medium text-amber-700 hover:bg-amber-50 hover:text-amber-800"
                                                aria-label={`Report delivery exception for ${p.trackingNumber}`}
                                                title="Report delivery exception"
                                              >
                                                <AlertTriangle className="h-3.5 w-3.5" />
                                                Exception
                                              </button>
                                            )}
                                            {canRemoveParcel && (
                                              <button
                                                type="button"
                                                onClick={() =>
                                                  askRemoveParcel(stop, p)
                                                }
                                                className="rounded p-1 text-slate-400 hover:bg-red-50 hover:text-red-600"
                                                aria-label={`Remove ${p.trackingNumber} from ${stop.stopName}`}
                                                title="Remove from stop"
                                              >
                                                <Trash2 className="h-3.5 w-3.5" />
                                              </button>
                                            )}
                                          </div>
                                        </td>
                                      )}
                                    </tr>
                                    );
                                  })}
                                </tbody>
                              </table>
                            </div>
                          )}

                          {/* Assign parcel control */}
                          {canAssignParcel && (
                            <div className="mt-3">
                              {parcelsLoading ? (
                                <p className="flex items-center gap-1.5 text-xs text-slate-500">
                                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                                  Loading parcels...
                                </p>
                              ) : parcelsError ? (
                                <div
                                  role="alert"
                                  className="flex items-center justify-between gap-2 text-xs text-red-600"
                                >
                                  <span>
                                    Could not load parcels: {parcelsError}
                                  </span>
                                  <button
                                    type="button"
                                    onClick={fetchParcelsList}
                                    className="shrink-0 font-medium underline hover:text-red-700"
                                  >
                                    Retry
                                  </button>
                                </div>
                              ) : truckParcels.length === 0 ? (
                                <p className="flex items-center gap-1.5 text-xs text-slate-500">
                                  <Package className="h-3.5 w-3.5" />
                                  No eligible active (non-Delivered) parcels are
                                  assigned to truck {route.truck.truckCode}.
                                  Assign active parcels to this truck in Parcel
                                  Management first.
                                </p>
                              ) : (
                                <div className="flex flex-col gap-2 sm:flex-row">
                                  <select
                                    value={selectedParcelId}
                                    onChange={(e) => {
                                      setSelectedParcels((prev) => ({
                                        ...prev,
                                        [stop.id]: e.target.value,
                                      }));
                                      if (stopAssignError) {
                                        setAssignErrors((prev) => ({
                                          ...prev,
                                          [stop.id]: "",
                                        }));
                                      }
                                    }}
                                    aria-label={`Select parcel to assign to ${stop.stopName}`}
                                    disabled={isAssigningThisStop}
                                    className="flex-1 rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-xs text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500 disabled:bg-slate-50"
                                  >
                                    <option value="">
                                      {assignableParcels.length === 0
                                        ? `All eligible active parcels on ${route.truck.truckCode} are already assigned on this route`
                                        : `Select an active parcel on ${route.truck.truckCode} to assign...`}
                                    </option>
                                    {assignableParcels.map((p) => (
                                      <option key={p.id} value={p.id}>
                                        {p.trackingNumber} — {p.destination} ·{" "}
                                        {p.weightKg} kg · {p.status}
                                      </option>
                                    ))}
                                  </select>
                                  <button
                                    type="button"
                                    onClick={() => handleAssignParcel(stop)}
                                    disabled={
                                      !selectedParcelId || isAssigningThisStop
                                    }
                                    className="inline-flex shrink-0 items-center justify-center gap-1.5 rounded-lg bg-blue-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
                                  >
                                    {isAssigningThisStop ? (
                                      <>
                                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                                        Assigning...
                                      </>
                                    ) : (
                                      <>
                                        <Plus className="h-3.5 w-3.5" />
                                        Assign Parcel
                                      </>
                                    )}
                                  </button>
                                </div>
                              )}

                              {stopAssignError && (
                                <p
                                  role="alert"
                                  className="mt-2 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-700"
                                >
                                  {stopAssignError}
                                </p>
                              )}
                            </div>
                          )}
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </section>
          </div>
        )}
      </aside>

      {stopFormOpen && (
        <RouteStopForm
          key={editingStop?.id ?? "new-stop"}
          stop={editingStop}
          defaultSequenceNumber={nextSequenceNumber}
          onSave={saveStop}
          onCancel={closeStopForm}
        />
      )}

      {/* Confirm Delete Stop */}
      {deletingStop && (
        <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !deletingStopBusy && setDeletingStop(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label="Confirm delete stop"
            className="relative w-full max-w-sm rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">
              Delete stop?
            </h2>
            <p className="mt-2 text-sm text-slate-500">
              Stop #{deletingStop.sequenceNumber} ({deletingStop.stopName}) will
              be removed from this route.
            </p>
            {deleteStopError && (
              <p
                role="alert"
                className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
              >
                {deleteStopError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setDeletingStop(null)}
                disabled={deletingStopBusy}
                className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                {deleteStopError ? "Close" : "Cancel"}
              </button>
              <button
                type="button"
                onClick={confirmDeleteStop}
                disabled={deletingStopBusy}
                className="rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700 disabled:cursor-not-allowed disabled:opacity-60"
              >
                {deletingStopBusy ? "Deleting..." : "Delete"}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Confirm Remove Parcel */}
      {removingParcel && (
        <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !removingParcelBusy && setRemovingParcel(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label="Confirm remove parcel"
            className="relative w-full max-w-sm rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">
              Remove parcel assignment?
            </h2>
            <p className="mt-2 text-sm text-slate-500">
              {removingParcel.parcel.trackingNumber} will be removed from stop{" "}
              {removingParcel.stop.stopName}. The parcel record itself will not
              be deleted.
            </p>
            {removeParcelError && (
              <p
                role="alert"
                className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
              >
                {removeParcelError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setRemovingParcel(null)}
                disabled={removingParcelBusy}
                className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                {removeParcelError ? "Close" : "Cancel"}
              </button>
              <button
                type="button"
                onClick={confirmRemoveParcel}
                disabled={removingParcelBusy}
                className="rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700 disabled:cursor-not-allowed disabled:opacity-60"
              >
                {removingParcelBusy ? "Removing..." : "Remove"}
              </button>
            </div>
          </div>
        </div>
      )}
      {/* Report Delivery Exception Modal */}
      {canManage && exceptionTarget && (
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
                  . This marks the parcel as Exception and raises a High-severity
                  operational alert.
                </p>
              </div>
              <button
                type="button"
                onClick={() => !exceptionBusy && setExceptionTarget(null)}
                className="rounded-md p-1 text-slate-400 hover:bg-slate-100 hover:text-slate-600"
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
                  placeholder="e.g. Driver Name"
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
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
                className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={submitDeliveryException}
                disabled={exceptionBusy}
                className="rounded-lg bg-amber-600 px-4 py-2 text-sm font-medium text-white hover:bg-amber-700 disabled:cursor-not-allowed disabled:opacity-60"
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
