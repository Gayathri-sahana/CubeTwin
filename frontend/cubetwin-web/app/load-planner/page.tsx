"use client";

import { useEffect, useState } from "react";
import dynamic from "next/dynamic";
import {
  AlertCircle,
  Boxes,
  CheckCircle2,
  Loader2,
  Play,
  Save,
  ShieldCheck,
  Trash2,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import PlacementManifest from "@/components/load-planner/PlacementManifest";
import UtilizationSummary from "@/components/load-planner/UtilizationSummary";
import {
  confirmLoadPlan,
  deleteLoadPlan,
  generateLoadPlan,
  getLoadPlan,
  getLoadPlans,
} from "@/lib/api/load-plans";
import { getTrucks } from "@/lib/api/trucks";
import { getRoute, getRoutes } from "@/lib/api/routes";
import { getLoadPlannerReadyParcels } from "@/lib/api/conveyor-vision";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import type { LoadPlan, LoadPlanItem } from "@/lib/types/load-plan";
import type { Parcel } from "@/lib/types/parcel";
import type { RouteDetail, RouteSummary } from "@/lib/types/route";
import type { Truck } from "@/lib/types/truck";
import {
  filterEligibleParcelsForSession,
  isParcelEligibleForTruck,
} from "@/lib/utils/load-planner-filters";
import { formatDimensionsM } from "@/lib/utils/units";

const TruckViewport3D = dynamic(
  () => import("@/components/load-planner/TruckViewport3D"),
  {
    ssr: false,
    loading: () => (
      <div className="flex h-[440px] items-center justify-center rounded-xl border border-slate-200 bg-slate-900 text-sm text-slate-300">
        Initializing 3D cargo viewport...
      </div>
    ),
  },
);

export default function LoadPlannerPage() {
  const { user } = useAuth();
  const canFinalizePlans = isSupervisorOrAdmin(user);

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [routes, setRoutes] = useState<RouteSummary[]>([]);
  const [eligibleParcels, setEligibleParcels] = useState<Parcel[]>([]);
  const [savedPlans, setSavedPlans] = useState<LoadPlan[]>([]);

  const [selectedTruckId, setSelectedTruckId] = useState("");
  const [selectedRouteId, setSelectedRouteId] = useState("");
  const [selectedRouteDetail, setSelectedRouteDetail] = useState<RouteDetail | null>(null);
  const [selectedParcelIds, setSelectedParcelIds] = useState<string[]>([]);
  const [activePlan, setActivePlan] = useState<LoadPlan | null>(null);
  const [selectedParcel, setSelectedParcel] = useState<LoadPlanItem | null>(
    null,
  );

  const [loading, setLoading] = useState(true);
  const [working, setWorking] = useState(false);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");

  async function refreshData(preserveSelection = true) {
    const [truckList, readyList, planList, routeList] = await Promise.all([
      getTrucks(),
      getLoadPlannerReadyParcels(),
      getLoadPlans(),
      getRoutes(),
    ]);
    setTrucks(truckList);
    setEligibleParcels(readyList);
    setSavedPlans(planList);
    setRoutes(routeList);

    if (!preserveSelection || !selectedTruckId) {
      const firstAvailable =
        truckList.find((t) => t.status !== "Maintenance")?.id ?? "";
      setSelectedTruckId(firstAvailable);
    }

    const unassignedIds = readyList
      .filter((p) => p.truckId === null)
      .map((p) => p.id);
    if (!preserveSelection) {
      setSelectedParcelIds(unassignedIds);
    } else {
      const validIds = new Set(readyList.map((p) => p.id));
      setSelectedParcelIds((prev) => prev.filter((id) => validIds.has(id)));
    }
  }

  useEffect(() => {
    let cancelled = false;
    Promise.allSettled([
      getTrucks(),
      getLoadPlannerReadyParcels(),
      getLoadPlans(),
      getRoutes(),
    ])
      .then(([trucksRes, readyRes, plansRes, routesRes]) => {
        if (cancelled) return;
        const errors: string[] = [];

        if (trucksRes.status === "fulfilled") {
          const truckList = trucksRes.value;
          setTrucks(truckList);
          const firstAvailable =
            truckList.find((t) => t.status !== "Maintenance")?.id ?? "";
          setSelectedTruckId(firstAvailable);
        } else {
          errors.push(
            trucksRes.reason instanceof Error
              ? trucksRes.reason.message
              : "Could not load trucks.",
          );
        }

        if (readyRes.status === "fulfilled") {
          const readyList = readyRes.value;
          setEligibleParcels(readyList);
          setSelectedParcelIds(
            readyList.filter((p) => p.truckId === null).map((p) => p.id),
          );
        } else {
          errors.push(
            readyRes.reason instanceof Error
              ? readyRes.reason.message
              : "Could not load eligible parcels.",
          );
        }

        if (plansRes.status === "fulfilled") {
          setSavedPlans(plansRes.value);
        } else {
          errors.push(
            plansRes.reason instanceof Error
              ? plansRes.reason.message
              : "Could not load saved loading plans.",
          );
        }

        if (routesRes.status === "fulfilled") {
          setRoutes(routesRes.value);
        }

        if (errors.length > 0) {
          setError(errors.join(" "));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const selectedTruck =
    trucks.find((t) => t.id === selectedTruckId) ?? null;
  const selectedTruckCode = selectedTruck?.truckCode.toUpperCase() ?? null;
  const isTruckSelectable =
    selectedTruck !== null && selectedTruck.status !== "Maintenance";

  const displayedEligibleParcels = filterEligibleParcelsForSession(
    eligibleParcels,
    selectedTruckCode,
    selectedRouteDetail,
  );

  const selectableSelectedParcelIds = selectedParcelIds.filter((id) =>
    displayedEligibleParcels.some((p) => p.id === id),
  );

  const truckRoutes = routes.filter(
    (r) =>
      r.truckId === selectedTruckId &&
      (r.status === "Planned" || r.status === "InProgress"),
  );

  function handleClearActivePlan() {
    setActivePlan(null);
    setSelectedParcel(null);
    setError("");
    setSuccess("");
  }

  function handleSelectTruck(nextTruckId: string) {
    setSelectedTruckId(nextTruckId);
    setSelectedRouteId("");
    setSelectedRouteDetail(null);
    setActivePlan(null);
    setSelectedParcel(null);
    setError("");
    setSuccess("");
    const nextTruck = trucks.find((t) => t.id === nextTruckId) ?? null;
    const nextTruckCode = nextTruck?.truckCode.toUpperCase() ?? null;
    setSelectedParcelIds((prev) =>
      prev.filter((id) => {
        const parcel = eligibleParcels.find((p) => p.id === id);
        return parcel ? isParcelEligibleForTruck(parcel, nextTruckCode) : false;
      }),
    );
  }

  async function handleSelectRoute(nextRouteId: string) {
    setSelectedRouteId(nextRouteId);
    setSelectedRouteDetail(null);
    setActivePlan(null);
    setSelectedParcel(null);
    setError("");
    setSuccess("");
    if (!nextRouteId) {
      return;
    }
    try {
      const detail = await getRoute(nextRouteId);
      setSelectedRouteDetail(detail);
      const routeParcels = filterEligibleParcelsForSession(
        eligibleParcels,
        selectedTruckCode,
        detail,
      );
      setSelectedParcelIds(routeParcels.map((p) => p.id));
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not load route stops.",
      );
    }
  }

  function toggleParcel(id: string) {
    const parcel = displayedEligibleParcels.find((p) => p.id === id);
    if (!parcel || !isParcelEligibleForTruck(parcel, selectedTruckCode)) {
      return;
    }
    setSelectedParcelIds((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id],
    );
  }

  async function handleGenerate(saveAsDraft: boolean) {
    if (!selectedTruckId || !isTruckSelectable || working) return;
    const validParcelIds = selectableSelectedParcelIds;
    if (validParcelIds.length === 0) {
      setError("Select at least one eligible parcel to generate a loading plan.");
      return;
    }

    setWorking(true);
    setError("");
    setSuccess("");
    setSelectedParcel(null);
    try {
      const plan = await generateLoadPlan({
        truckId: selectedTruckId,
        routeId: selectedRouteId || undefined,
        parcelIds: validParcelIds,
        includeAllEligible: false,
        saveAsDraft,
      });
      setActivePlan(plan);
      if (saveAsDraft) {
        setSavedPlans(await getLoadPlans());
        setSuccess(
          `Draft loading plan ${plan.planCode} saved (${plan.parcelCount} placed, ${plan.unplacedCount} unplaced).`,
        );
      }
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not generate loading plan.",
      );
    } finally {
      setWorking(false);
    }
  }

  async function handleConfirm() {
    if (!activePlan?.id || working) return;
    setWorking(true);
    setError("");
    setSuccess("");
    try {
      const confirmed = await confirmLoadPlan(activePlan.id);
      setActivePlan(confirmed);
      await refreshData(true);
      emitNotificationsUpdated();
      setSuccess(
        `Loading plan ${confirmed.planCode} confirmed. Placed parcels are now assigned to ${confirmed.truckCode} with status Loading.`,
      );
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not confirm loading plan.",
      );
    } finally {
      setWorking(false);
    }
  }

  async function handleDeleteDraft() {
    if (!activePlan?.id || activePlan.status !== "Draft" || working) return;
    setWorking(true);
    setError("");
    setSuccess("");
    try {
      const code = activePlan.planCode;
      await deleteLoadPlan(activePlan.id);
      setActivePlan(null);
      setSelectedParcel(null);
      setSavedPlans(await getLoadPlans());
      setSuccess(`Draft plan ${code} deleted.`);
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not delete draft plan.",
      );
    } finally {
      setWorking(false);
    }
  }

  async function handleSelectSavedPlan(id: string) {
    if (!id) {
      handleClearActivePlan();
      return;
    }
    setWorking(true);
    setError("");
    setSuccess("");
    setSelectedParcel(null);
    try {
      const loaded = await getLoadPlan(id);
      setActivePlan(loaded);
      setSelectedTruckId(loaded.truckId);
      setSelectedRouteId(loaded.routeId ?? "");
      if (loaded.routeId) {
        try {
          setSelectedRouteDetail(await getRoute(loaded.routeId));
        } catch {
          setSelectedRouteDetail(null);
        }
      } else {
        setSelectedRouteDetail(null);
      }
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not load selected plan.",
      );
    } finally {
      setWorking(false);
    }
  }

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            3D Volumetric Load Planner
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Generate deterministic 3D cargo bay placements in metres, inspect loading order, and confirm truck assignments.
          </p>
        </div>
      </section>

      {loading ? (
        <div className="flex min-h-64 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading trucks, verified parcels, and saved plans...
        </div>
      ) : (
        <>
          <section className="grid grid-cols-1 gap-6 lg:grid-cols-3">
            <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
              <h2 className="text-sm font-semibold text-slate-900">
                1. Select Truck &amp; Saved Plans
              </h2>

              <label className="mt-3 block">
                <span className="mb-1 block text-xs font-medium text-slate-600">
                  Target Truck
                </span>
                <select
                  value={selectedTruckId}
                  onChange={(e) => handleSelectTruck(e.target.value)}
                  disabled={trucks.length === 0 || working}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                >
                  {trucks.length === 0 ? (
                    <option value="">No trucks available</option>
                  ) : (
                    <>
                      {!selectedTruckId && (
                        <option value="">No operational truck available</option>
                      )}
                      {trucks.map((t) => {
                        const inMaintenance = t.status === "Maintenance";
                        return (
                          <option
                            key={t.id}
                            value={t.id}
                            disabled={inMaintenance}
                          >
                            {t.truckCode} ({t.truckType}) ·{" "}
                            {t.lengthM}×{t.widthM}×{t.heightM}m ·{" "}
                            {t.remainingWeight}kg free
                            {inMaintenance ? " · Unavailable (Maintenance)" : ""}
                          </option>
                        );
                      })}
                    </>
                  )}
                </select>
              </label>
              {trucks.length > 0 && !isTruckSelectable && (
                <p className="mt-1.5 text-xs font-medium text-amber-700">
                  All trucks are currently in Maintenance and unavailable for load planning.
                </p>
              )}

              <label className="mt-4 block">
                <span className="mb-1 block text-xs font-medium text-slate-600">
                  Delivery Route (LIFO Order)
                </span>
                <select
                  value={selectedRouteId}
                  onChange={(e) => handleSelectRoute(e.target.value)}
                  disabled={!isTruckSelectable || working}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                >
                  <option value="">None (Manual Delivery Sequence)</option>
                  {truckRoutes.map((r) => (
                    <option key={r.id} value={r.id}>
                      {r.routeCode} — {r.routeName} ({r.stopCount} stops · {r.parcelCount} parcels)
                    </option>
                  ))}
                </select>
              </label>
              {selectedRouteDetail && selectedRouteDetail.stops.length > 0 && (
                <div className="mt-2 rounded-lg border border-indigo-100 bg-indigo-50/70 p-2.5 text-xs text-indigo-950">
                  <div className="font-medium text-indigo-900">
                    LIFO Unload Order (Rear Door → Cab):
                  </div>
                  <div className="mt-1 flex flex-wrap gap-1">
                    {selectedRouteDetail.stops.map((s) => (
                      <span
                        key={s.id}
                        className="rounded bg-white px-1.5 py-0.5 text-[11px] font-medium text-indigo-800 shadow-xs"
                      >
                        #{s.sequenceNumber} {s.stopName} ({s.parcelCount})
                      </span>
                    ))}
                  </div>
                </div>
              )}

              {savedPlans.length > 0 && (
                <div className="mt-4">
                  <div className="mb-1 flex items-center justify-between">
                    <span className="text-xs font-medium text-slate-600">
                      Load Saved Plan ({savedPlans.length})
                    </span>
                    {activePlan && (
                      <button
                        type="button"
                        onClick={handleClearActivePlan}
                        disabled={working}
                        className="text-xs font-medium text-blue-600 hover:underline disabled:opacity-50"
                      >
                        Clear / New Session
                      </button>
                    )}
                  </div>
                  <select
                    aria-label="Load Saved Plan"
                    value={activePlan?.id ?? ""}
                    onChange={(e) => handleSelectSavedPlan(e.target.value)}
                    disabled={working}
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="">New planning session (no saved plan)</option>
                    {savedPlans.map((lp) => (
                      <option key={lp.id ?? lp.planCode} value={lp.id ?? ""}>
                        {lp.planCode} — {lp.truckCode} ({lp.status} ·{" "}
                        {lp.parcelCount} placed)
                      </option>
                    ))}
                  </select>
                </div>
              )}

              <div className="mt-5 flex flex-wrap gap-2">
                <button
                  type="button"
                  onClick={() => handleGenerate(false)}
                  disabled={!isTruckSelectable || working}
                  className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg bg-blue-600 px-3 py-2 text-xs font-medium text-white hover:bg-blue-700 disabled:opacity-60"
                >
                  {working ? (
                    <Loader2 className="h-3.5 w-3.5 animate-spin" />
                  ) : (
                    <Play className="h-3.5 w-3.5" />
                  )}
                  Generate Preview
                </button>
                <button
                  type="button"
                  onClick={() => handleGenerate(true)}
                  disabled={!isTruckSelectable || working}
                  className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-xs font-medium text-slate-800 hover:bg-slate-50 disabled:opacity-60"
                >
                  <Save className="h-3.5 w-3.5" />
                  Save Draft
                </button>
              </div>

              {canFinalizePlans && activePlan?.isSaved && activePlan.status === "Draft" && (
                <div className="mt-3 flex gap-2 border-t border-slate-100 pt-3">
                  <button
                    type="button"
                    onClick={handleConfirm}
                    disabled={working || activePlan.parcelCount === 0}
                    className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg bg-emerald-600 px-3 py-2 text-xs font-medium text-white hover:bg-emerald-700 disabled:opacity-60"
                  >
                    <ShieldCheck className="h-3.5 w-3.5" />
                    Confirm Plan
                  </button>
                  <button
                    type="button"
                    onClick={handleDeleteDraft}
                    disabled={working}
                    className="inline-flex items-center justify-center gap-1 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs font-medium text-red-700 hover:bg-red-100 disabled:opacity-60"
                    aria-label="Delete draft plan"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              )}
            </div>

            <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm lg:col-span-2">
              <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
                <h2 className="text-sm font-semibold text-slate-900">
                  2. Eligible Parcels ({selectableSelectedParcelIds.length} selected of{" "}
                  {displayedEligibleParcels.length})
                </h2>
                <div className="flex gap-2">
                  <button
                    type="button"
                    onClick={() =>
                      setSelectedParcelIds(
                        displayedEligibleParcels
                          .filter((p) => p.truckId === null)
                          .map((p) => p.id),
                      )
                    }
                    className="text-xs font-medium text-blue-600 hover:underline"
                  >
                    Select Unassigned
                  </button>
                  <button
                    type="button"
                    onClick={() => setSelectedParcelIds([])}
                    className="text-xs font-medium text-slate-500 hover:underline"
                  >
                    Clear
                  </button>
                </div>
              </div>

              {displayedEligibleParcels.length === 0 ? (
                <div className="flex min-h-36 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-4 text-center">
                  <p className="text-sm font-medium text-slate-700">
                    {selectedRouteDetail
                      ? "No eligible parcels on open stops for the selected route"
                      : selectedTruckCode
                        ? `No eligible parcels available for ${selectedTruckCode}`
                        : "No Load-Planner-ready parcels"}
                  </p>
                  <p className="mt-1 text-xs text-slate-500">
                    {selectedRouteDetail
                      ? "Assign verified parcels to an open stop on this route or switch to Manual Delivery Sequence."
                      : "Register unassigned parcels or parcels assigned to this truck in Conveyor Vision first."}
                  </p>
                </div>
              ) : (
                <div className="max-h-52 overflow-y-auto rounded-lg border border-slate-200">
                  <table className="w-full text-left text-xs">
                    <thead className="sticky top-0 border-b border-slate-200 bg-slate-50 uppercase text-slate-500">
                      <tr>
                        <th className="w-8 px-3 py-2" />
                        <th className="px-3 py-2 font-medium">Tracking #</th>
                        <th className="px-3 py-2 font-medium">Dimensions (m)</th>
                        <th className="px-3 py-2 font-medium">Weight</th>
                        <th className="px-3 py-2 font-medium">Stop #</th>
                        <th className="px-3 py-2 font-medium">Truck</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-100">
                      {displayedEligibleParcels.map((p) => {
                        const checked = selectedParcelIds.includes(p.id);
                        return (
                          <tr
                            key={p.id}
                            onClick={() => toggleParcel(p.id)}
                            className="cursor-pointer hover:bg-slate-50"
                          >
                            <td className="px-3 py-2">
                              <input
                                type="checkbox"
                                checked={checked}
                                onChange={() => toggleParcel(p.id)}
                                onClick={(e) => e.stopPropagation()}
                                className="h-3.5 w-3.5 rounded border-slate-300"
                              />
                            </td>
                            <td className="px-3 py-2 font-medium text-slate-900">
                              {p.trackingNumber}
                              {p.fragile && (
                                <span className="ml-1.5 rounded bg-amber-50 px-1.5 py-0.5 text-[10px] text-amber-700">
                                  Fragile
                                </span>
                              )}
                            </td>
                            <td className="whitespace-nowrap px-3 py-2 text-slate-700">
                              {formatDimensionsM(p.lengthM, p.widthM, p.heightM)}
                            </td>
                            <td className="whitespace-nowrap px-3 py-2 text-slate-700">
                              {p.weightKg} kg
                            </td>
                            <td className="px-3 py-2 text-slate-700">
                              {p.deliverySequence}
                            </td>
                            <td className="px-3 py-2 text-slate-500">
                              {p.truckId ?? "Unassigned"}
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </section>

          {error && (
            <div
              role="alert"
              className="flex items-start gap-2 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700"
            >
              <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
              <span>{error}</span>
            </div>
          )}

          {success && (
            <div
              role="status"
              className="flex items-start gap-2 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800"
            >
              <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" />
              <span>{success}</span>
            </div>
          )}

          {activePlan ? (
            <div className="space-y-6">
              <UtilizationSummary plan={activePlan} />
              <TruckViewport3D
                key={`${activePlan.id ?? activePlan.planCode}-${activePlan.createdAtUtc}-${activePlan.placedParcels.length}`}
                truckLengthM={activePlan.truckLengthM}
                truckWidthM={activePlan.truckWidthM}
                truckHeightM={activePlan.truckHeightM}
                truckCode={activePlan.truckCode}
                placedParcels={activePlan.placedParcels}
                selectedParcelId={selectedParcel?.parcelId ?? null}
                onSelectParcel={setSelectedParcel}
              />
              <PlacementManifest
                plan={activePlan}
                selectedParcel={selectedParcel}
                onSelectParcel={setSelectedParcel}
              />
            </div>
          ) : (
            <div className="flex min-h-56 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-white px-6 text-center">
              <Boxes className="h-9 w-9 text-slate-400" />
              <p className="mt-2 text-sm font-medium text-slate-800">
                No loading plan generated yet
              </p>
              <p className="mt-1 max-w-md text-xs text-slate-500">
                Select a truck and eligible parcels above, then click Generate Preview or Save Draft to visualize 3D cargo placement.
              </p>
            </div>
          )}
        </>
      )}
    </div>
  );
}
