"use client";

import { useEffect, useState, type FormEvent } from "react";
import { AlertCircle, Loader2, Lock, X } from "lucide-react";
import {
  parcelStatuses,
  type Parcel,
  type ParcelInput,
  type ParcelStatus,
} from "@/lib/types/parcel";
import { getTrucks } from "@/lib/api/trucks";
import { assignParcelToStop, getRoute, getRoutes } from "@/lib/api/routes";
import { getLoadPlans } from "@/lib/api/load-plans";
import { truckStatusLabels, type Truck } from "@/lib/types/truck";
import type { LoadPlan } from "@/lib/types/load-plan";
import type { RouteStop, RouteSummary } from "@/lib/types/route";
import {
  deriveParcelDestinationAndSequence,
  findConfirmedLoadPlanForParcel,
  getAssignableStopsForParcelIntake,
  getRoutesForTruck,
  type ParcelSaveWorkflowResult,
  type RouteSelectionPayload,
} from "@/lib/utils/parcel-route-workflow";

type ParcelFormProps = {
  parcel: Parcel | null; // null = adding a new parcel
  existingParcels: Parcel[];
  onSave: (
    parcel: ParcelInput,
    routeSelection?: RouteSelectionPayload | null,
  ) => Promise<ParcelSaveWorkflowResult | void>;
  onRecoveryResolved?: () => Promise<void>;
  onCancel: () => void;
};

type FormErrors = Partial<Record<string, string>>;

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

function Field({
  label,
  error,
  children,
}: {
  label: string;
  error?: string;
  children: React.ReactNode;
}) {
  return (
    <label className="block">
      <span className="mb-1 block text-sm font-medium text-slate-700">
        {label}
      </span>
      {children}
      {error && <span className="mt-1 block text-xs text-red-600">{error}</span>}
    </label>
  );
}

export default function ParcelForm({
  parcel,
  existingParcels,
  onSave,
  onRecoveryResolved,
  onCancel,
}: ParcelFormProps) {
  const isEdit = parcel !== null;

  const [trackingNumber, setTrackingNumber] = useState(parcel?.trackingNumber ?? "");
  const [length, setLength] = useState(parcel ? String(parcel.lengthM) : "");
  const [width, setWidth] = useState(parcel ? String(parcel.widthM) : "");
  const [height, setHeight] = useState(parcel ? String(parcel.heightM) : "");
  const [weight, setWeight] = useState(parcel ? String(parcel.weightKg) : "");
  const [fragile, setFragile] = useState(parcel?.fragile ?? false);
  const [status, setStatus] = useState<ParcelStatus>(parcel?.status ?? "Received");
  const [truckId, setTruckId] = useState(parcel?.truckId ?? "");

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [trucksLoading, setTrucksLoading] = useState(true);
  const [trucksError, setTrucksError] = useState("");

  // Shared Truck -> Route -> Destination / Stop state for both Add and Edit
  const [allRoutes, setAllRoutes] = useState<RouteSummary[]>([]);
  const [routesLoading, setRoutesLoading] = useState(
    Boolean(parcel?.truckId || parcel?.routeId),
  );
  const [routesError, setRoutesError] = useState("");
  const [selectedRouteId, setSelectedRouteId] = useState(parcel?.routeId ?? "");
  const [routeStops, setRouteStops] = useState<RouteStop[]>([]);
  const [stopsLoading, setStopsLoading] = useState(Boolean(parcel?.routeId));
  const [stopsError, setStopsError] = useState("");
  const [selectedStopId, setSelectedStopId] = useState(parcel?.routeStopId ?? "");

  const [lockingLoadPlan, setLockingLoadPlan] = useState<LoadPlan | null>(null);
  const [recoveryParcel, setRecoveryParcel] = useState<Parcel | null>(null);
  const [retryingAssign, setRetryingAssign] = useState(false);

  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");

  const isDeliveredLocked = isEdit && parcel.status === "Delivered";
  const isLoadPlanLocked = isEdit && lockingLoadPlan !== null;
  const reassignmentLocked = isDeliveredLocked || isLoadPlanLocked;

  useEffect(() => {
    let cancelled = false;
    const shouldFetchRoutes = Boolean(parcel?.truckId || parcel?.routeId);

    Promise.allSettled([
      getTrucks(),
      shouldFetchRoutes ? getRoutes() : Promise.resolve([] as RouteSummary[]),
      parcel ? getLoadPlans() : Promise.resolve([] as LoadPlan[]),
      parcel?.routeId ? getRoute(parcel.routeId) : Promise.resolve(null),
    ]).then(([trucksRes, routesRes, plansRes, routeDetailRes]) => {
      if (cancelled) return;

      if (trucksRes.status === "fulfilled") {
        setTrucks(trucksRes.value);
        setTrucksError("");
      } else {
        setTrucksError(
          trucksRes.reason instanceof Error
            ? trucksRes.reason.message
            : "Could not load trucks.",
        );
      }
      setTrucksLoading(false);

      if (routesRes.status === "fulfilled") {
        setAllRoutes(routesRes.value);
        setRoutesError("");
      } else {
        setRoutesError(
          routesRes.reason instanceof Error
            ? routesRes.reason.message
            : "Could not load routes.",
        );
      }
      setRoutesLoading(false);

      if (plansRes.status === "fulfilled" && parcel) {
        setLockingLoadPlan(
          findConfirmedLoadPlanForParcel(plansRes.value, parcel.id),
        );
      }

      if (routeDetailRes.status === "fulfilled" && routeDetailRes.value) {
        const detail = routeDetailRes.value;
        const openStops = getAssignableStopsForParcelIntake(detail.stops);
        // Preserve the parcel's current stop in the dropdown even if that stop is Completed/Skipped.
        if (
          parcel?.routeStopId &&
          !openStops.some((s) => s.id === parcel.routeStopId)
        ) {
          const currentStop = detail.stops.find(
            (s) => s.id === parcel.routeStopId,
          );
          if (currentStop) {
            openStops.push(currentStop);
            openStops.sort((a, b) => a.sequenceNumber - b.sequenceNumber);
          }
        }
        setRouteStops(openStops);
        setStopsError("");
      } else if (routeDetailRes.status === "rejected") {
        setStopsError(
          routeDetailRes.reason instanceof Error
            ? routeDetailRes.reason.message
            : "Could not load stops for the assigned route.",
        );
      }
      setStopsLoading(false);
    });

    return () => {
      cancelled = true;
    };
  }, [parcel]);

  async function retryLoadTrucks() {
    setTrucksLoading(true);
    setTrucksError("");
    try {
      setTrucks(await getTrucks());
    } catch (error) {
      setTrucksError(
        error instanceof Error ? error.message : "Could not load trucks.",
      );
    } finally {
      setTrucksLoading(false);
    }
  }

  const assignedTruckCode = parcel?.truckId ?? null;
  const assignedTruckInList =
    assignedTruckCode !== null &&
    trucks.some((t) => t.truckCode === assignedTruckCode);
  const selectedTruck = trucks.find((t) => t.truckCode === truckId) ?? null;
  const eligibleRoutes = getRoutesForTruck(allRoutes, selectedTruck?.id, isEdit);
  const currentRouteInList =
    Boolean(selectedRouteId) &&
    eligibleRoutes.some((r) => r.id === selectedRouteId);
  const selectedStop = routeStops.find((s) => s.id === selectedStopId) ?? null;

  function formatTruckOption(truck: Truck) {
    const statusLabel = truckStatusLabels[truck.status];
    const remaining = `${truck.remainingWeight.toLocaleString()} kg remaining`;
    const isCurrent =
      assignedTruckCode !== null && truck.truckCode === assignedTruckCode;
    return `${truck.truckCode} (${truck.registrationNumber}) — ${statusLabel} · ${remaining}${isCurrent ? " · Current" : ""}`;
  }

  async function loadRoutesForTruck(targetTruck: Truck | null) {
    if (!targetTruck) {
      setRoutesError("");
      setRoutesLoading(false);
      return;
    }

    setRoutesLoading(true);
    setRoutesError("");
    try {
      setAllRoutes(await getRoutes());
    } catch (error) {
      setRoutesError(
        error instanceof Error ? error.message : "Could not load routes.",
      );
    } finally {
      setRoutesLoading(false);
    }
  }

  async function handleTruckChange(nextTruckCode: string) {
    if (reassignmentLocked) return;
    setTruckId(nextTruckCode);
    // Reset dependent Route and Destination selections whenever Truck changes.
    setSelectedRouteId("");
    setSelectedStopId("");
    setRouteStops([]);
    setStopsError("");
    setErrors((prev) => ({ ...prev, routeStop: undefined }));

    const nextTruck = trucks.find((t) => t.truckCode === nextTruckCode) ?? null;
    await loadRoutesForTruck(nextTruck);
  }

  async function handleSelectRoute(nextRouteId: string) {
    if (reassignmentLocked) return;
    setSelectedRouteId(nextRouteId);
    setSelectedStopId("");
    setRouteStops([]);
    setStopsError("");
    setErrors((prev) => ({ ...prev, routeStop: undefined }));

    if (!nextRouteId) return;

    setStopsLoading(true);
    try {
      const detail = await getRoute(nextRouteId);
      const validStatus = isEdit
        ? detail.status === "Planned" || detail.status === "InProgress"
        : detail.status === "Planned";
      if (!validStatus) {
        setStopsError(
          `Route ${detail.routeCode} is ${detail.status} and cannot accept parcel assignments.`,
        );
        return;
      }
      if (selectedTruck && detail.truckId !== selectedTruck.id) {
        setStopsError(
          `Route ${detail.routeCode} does not belong to truck ${selectedTruck.truckCode}.`,
        );
        return;
      }
      setRouteStops(getAssignableStopsForParcelIntake(detail.stops));
    } catch (error) {
      setStopsError(
        error instanceof Error
          ? error.message
          : "Could not load stops for the selected route.",
      );
    } finally {
      setStopsLoading(false);
    }
  }

  function isPositive(value: string) {
    const n = Number(value);
    return value.trim() !== "" && Number.isFinite(n) && n > 0;
  }

  function validate(): FormErrors {
    const e: FormErrors = {};
    const tracking = trackingNumber.trim();
    if (!tracking) {
      e.trackingNumber = "Tracking number is required.";
    } else if (
      existingParcels.some(
        (p) =>
          p.id !== parcel?.id &&
          p.trackingNumber.toLowerCase() === tracking.toLowerCase(),
      )
    ) {
      e.trackingNumber = "This tracking number already exists.";
    }

    if (!isPositive(length)) e.length = "Enter a positive number.";
    if (!isPositive(width)) e.width = "Enter a positive number.";
    if (!isPositive(height)) e.height = "Enter a positive number.";
    if (!isPositive(weight)) e.weight = "Enter a positive number.";

    if (selectedRouteId && !selectedStopId) {
      e.routeStop =
        "Select a destination stop on the chosen route, or clear the route selection.";
    }

    return e;
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (saving || recoveryParcel) return;
    const found = validate();
    setErrors(found);
    setServerError("");
    if (Object.keys(found).length > 0) return;

    const derived = deriveParcelDestinationAndSequence(
      selectedStop,
      parcel
        ? {
            destination: parcel.destination,
            deliverySequence: parcel.deliverySequence,
          }
        : undefined,
    );

    const routeSelection: RouteSelectionPayload | null =
      selectedRouteId && selectedStopId
        ? { routeId: selectedRouteId, stopId: selectedStopId }
        : null;

    setSaving(true);
    try {
      const result = await onSave(
        {
          trackingNumber: trackingNumber.trim(),
          destination: derived.destination,
          lengthM: Number(length),
          widthM: Number(width),
          heightM: Number(height),
          weightKg: Number(weight),
          deliverySequence: derived.deliverySequence,
          fragile,
          status,
          truckId: truckId || null,
          routeId: selectedRouteId || null,
          routeStopId: selectedStopId || null,
          syncRouteAssignment: true,
        },
        routeSelection,
      );

      if (result && result.status === "partial_failure") {
        setRecoveryParcel(result.parcel);
        setServerError(
          `Parcel ${result.parcel.trackingNumber} was saved, but route stop assignment failed: ${result.errorMessage}`,
        );
        setSaving(false);
      }
    } catch (error) {
      setServerError(
        error instanceof Error ? error.message : "Could not save the parcel.",
      );
      setSaving(false);
    }
  }

  async function handleRetryRouteAssignment() {
    if (!recoveryParcel || !selectedRouteId || !selectedStopId || retryingAssign)
      return;
    setRetryingAssign(true);
    setServerError("");
    try {
      await assignParcelToStop(selectedRouteId, selectedStopId, recoveryParcel.id);
      if (onRecoveryResolved) {
        await onRecoveryResolved();
      } else {
        onCancel();
      }
    } catch (error) {
      setServerError(
        `Parcel ${recoveryParcel.trackingNumber} was saved, but retry failed: ${
          error instanceof Error
            ? error.message
            : "Could not assign parcel to stop."
        }`,
      );
    } finally {
      setRetryingAssign(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !saving && !retryingAssign && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="dialog"
        aria-modal="true"
        aria-label={isEdit ? "Edit parcel" : "Add parcel"}
        className="relative max-h-full w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            {isEdit ? "Edit Parcel" : "Add Parcel"}
          </h2>
          <button
            type="button"
            onClick={onCancel}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close form"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="space-y-4">
          {/* 1. Tracking Number */}
          <Field label="Tracking number" error={errors.trackingNumber}>
            <input
              className={inputClass}
              value={trackingNumber}
              onChange={(e) => setTrackingNumber(e.target.value)}
              placeholder="CT-1011"
              disabled={Boolean(recoveryParcel)}
            />
          </Field>

          {/* 2. Length, Width and Height */}
          <div className="grid grid-cols-3 gap-2">
            <Field label="Length (m)" error={errors.length}>
              <input
                className={inputClass}
                type="number"
                min="0"
                step="any"
                value={length}
                onChange={(e) => setLength(e.target.value)}
                disabled={Boolean(recoveryParcel)}
              />
            </Field>
            <Field label="Width (m)" error={errors.width}>
              <input
                className={inputClass}
                type="number"
                min="0"
                step="any"
                value={width}
                onChange={(e) => setWidth(e.target.value)}
                disabled={Boolean(recoveryParcel)}
              />
            </Field>
            <Field label="Height (m)" error={errors.height}>
              <input
                className={inputClass}
                type="number"
                min="0"
                step="any"
                value={height}
                onChange={(e) => setHeight(e.target.value)}
                disabled={Boolean(recoveryParcel)}
              />
            </Field>
          </div>

          {/* 3. Weight */}
          <Field label="Weight (kg)" error={errors.weight}>
            <input
              className={inputClass}
              type="number"
              min="0"
              step="any"
              value={weight}
              onChange={(e) => setWeight(e.target.value)}
              disabled={Boolean(recoveryParcel)}
            />
          </Field>

          {/* 4. Fragile Parcel checkbox */}
          <label className="flex items-center gap-2 text-sm text-slate-700">
            <input
              type="checkbox"
              checked={fragile}
              onChange={(e) => setFragile(e.target.checked)}
              disabled={Boolean(recoveryParcel)}
              className="h-4 w-4 rounded border-slate-300"
            />
            Fragile parcel
          </label>

          {reassignmentLocked && (
            <div className="flex items-start gap-2 rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-800">
              <Lock className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <span>
                {isDeliveredLocked
                  ? "This parcel is Delivered and cannot be reassigned to another truck, route, or stop."
                  : `This parcel is locked in ${lockingLoadPlan?.status} loading plan ${lockingLoadPlan?.planCode} and cannot be reassigned to another truck, route, or stop.`}
              </span>
            </div>
          )}

          {/* 5. Truck Assignment */}
          <div>
            <Field label="Truck assignment">
              <select
                className={`${inputClass} disabled:bg-slate-50 disabled:text-slate-500`}
                value={truckId}
                onChange={(e) => void handleTruckChange(e.target.value)}
                disabled={
                  trucksLoading ||
                  saving ||
                  reassignmentLocked ||
                  Boolean(recoveryParcel)
                }
              >
                <option value="">
                  {trucksLoading && !truckId ? "Loading trucks..." : "Unassigned"}
                </option>
                {assignedTruckCode && !assignedTruckInList && (
                  <option value={assignedTruckCode}>
                    {assignedTruckCode} (Current assignment)
                  </option>
                )}
                {trucks.map((t) => {
                  const isMaintenanceLocked =
                    t.status === "Maintenance" &&
                    t.truckCode !== assignedTruckCode;
                  return (
                    <option
                      key={t.id}
                      value={t.truckCode}
                      disabled={isMaintenanceLocked}
                    >
                      {formatTruckOption(t)}
                      {t.status === "Maintenance"
                        ? " — Unavailable (Maintenance)"
                        : ""}
                    </option>
                  );
                })}
              </select>
            </Field>
            {trucksLoading ? (
              <p className="mt-1.5 flex items-center gap-1.5 text-xs text-slate-500">
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                Loading trucks...
              </p>
            ) : trucksError ? (
              <div
                role="alert"
                className="mt-1.5 flex items-center justify-between gap-2 text-xs text-red-600"
              >
                <span>Could not load trucks: {trucksError}</span>
                <button
                  type="button"
                  onClick={retryLoadTrucks}
                  className="shrink-0 font-medium underline hover:text-red-700"
                >
                  Retry
                </button>
              </div>
            ) : trucks.length === 0 ? (
              <p className="mt-1.5 text-xs text-slate-500">
                No trucks available yet. Add a truck in Truck Management to assign parcels.
              </p>
            ) : selectedTruck ? (
              <div className="mt-1.5 space-y-1 text-xs">
                <p className="text-slate-500">
                  {selectedTruck.truckType} · Status:{" "}
                  {truckStatusLabels[selectedTruck.status]} · Remaining capacity:{" "}
                  {selectedTruck.remainingWeight.toLocaleString()} kg (of{" "}
                  {selectedTruck.maxWeightCapacityKg.toLocaleString()} kg max)
                </p>
                {selectedTruck.status === "Maintenance" && status !== "Delivered" && (
                  <p className="font-medium text-amber-700">
                    This truck is in Maintenance and cannot be assigned active parcels. Choose an Available truck or leave unassigned.
                  </p>
                )}
              </div>
            ) : null}
          </div>

          {/* 6. Route Assignment */}
          <div>
            <Field
              label={
                isEdit
                  ? "Route assignment (Active routes)"
                  : "Route assignment (Planned routes)"
              }
            >
              <select
                className={`${inputClass} disabled:bg-slate-50 disabled:text-slate-500`}
                value={selectedRouteId}
                onChange={(e) => void handleSelectRoute(e.target.value)}
                disabled={
                  !selectedTruck ||
                  routesLoading ||
                  saving ||
                  reassignmentLocked ||
                  Boolean(recoveryParcel)
                }
              >
                <option value="">
                  {!selectedTruck
                    ? "Select a truck first"
                    : routesLoading
                      ? "Loading routes..."
                      : "No route (Unassigned)"}
                </option>
                {selectedRouteId && !currentRouteInList && parcel?.routeCode && (
                  <option value={selectedRouteId}>
                    {parcel.routeCode} — {parcel.routeName ?? "Current route"} (Current)
                  </option>
                )}
                {eligibleRoutes.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.routeCode} — {r.routeName} ({r.truck.truckCode})
                  </option>
                ))}
              </select>
            </Field>
            {selectedTruck && routesLoading ? (
              <p className="mt-1.5 flex items-center gap-1.5 text-xs text-slate-500">
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                Loading routes for {selectedTruck.truckCode}...
              </p>
            ) : selectedTruck && routesError ? (
              <div
                role="alert"
                className="mt-1.5 flex items-center justify-between gap-2 text-xs text-red-600"
              >
                <span>Could not load routes: {routesError}</span>
                <button
                  type="button"
                  onClick={() => void loadRoutesForTruck(selectedTruck)}
                  className="font-medium underline"
                >
                  Retry
                </button>
              </div>
            ) : selectedTruck && eligibleRoutes.length === 0 && !selectedRouteId ? (
              <p className="mt-1.5 text-xs text-slate-500">
                No {isEdit ? "active" : "Planned"} routes found for{" "}
                {selectedTruck.truckCode}. You can still save the parcel without a route.
              </p>
            ) : null}
          </div>

          {/* 7. Destination / Route Stop */}
          <div>
            <Field label="Destination / Route stop" error={errors.routeStop}>
              <select
                className={`${inputClass} disabled:bg-slate-50 disabled:text-slate-500`}
                value={selectedStopId}
                onChange={(e) => {
                  setSelectedStopId(e.target.value);
                  setErrors((prev) => ({ ...prev, routeStop: undefined }));
                }}
                disabled={
                  !selectedRouteId ||
                  stopsLoading ||
                  saving ||
                  reassignmentLocked ||
                  Boolean(recoveryParcel)
                }
              >
                <option value="">
                  {!selectedRouteId
                    ? "Select a route first"
                    : stopsLoading
                      ? "Loading stops..."
                      : routeStops.length === 0
                        ? "No open stops available"
                        : "Select a destination stop..."}
                </option>
                {routeStops.map((s) => (
                  <option key={s.id} value={s.id}>
                    Stop #{s.sequenceNumber} — {s.destination} ({s.stopName})
                  </option>
                ))}
              </select>
            </Field>
            {selectedRouteId && stopsLoading ? (
              <p className="mt-1.5 flex items-center gap-1.5 text-xs text-slate-500">
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                Loading route stops...
              </p>
            ) : selectedRouteId && stopsError ? (
              <p role="alert" className="mt-1.5 text-xs text-red-600">
                {stopsError}
              </p>
            ) : selectedRouteId && !stopsLoading && routeStops.length === 0 ? (
              <p className="mt-1.5 text-xs text-amber-700">
                This route has no open stops. Add a stop in Fleet &amp; Routes or clear the route selection.
              </p>
            ) : selectedStop ? (
              <p className="mt-1.5 text-xs text-blue-700">
                Derived Destination: <strong>{selectedStop.destination}</strong> · Delivery Sequence:{" "}
                <strong>#{selectedStop.sequenceNumber}</strong>
              </p>
            ) : null}
          </div>

          {/* 8. Status */}
          <Field label="Status">
            <select
              className={inputClass}
              value={status}
              onChange={(e) => setStatus(e.target.value as ParcelStatus)}
              disabled={isDeliveredLocked || Boolean(recoveryParcel)}
            >
              {parcelStatuses.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
          </Field>
        </div>

        {serverError && (
          <div
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            <div className="flex items-start gap-2">
              <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
              <span>{serverError}</span>
            </div>
            {recoveryParcel && (
              <div className="mt-3 flex flex-wrap gap-2">
                <button
                  type="button"
                  onClick={() => void handleRetryRouteAssignment()}
                  disabled={retryingAssign}
                  className="rounded-md bg-red-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-red-700 disabled:opacity-60"
                >
                  {retryingAssign ? "Retrying..." : "Retry Route Assignment"}
                </button>
                <button
                  type="button"
                  onClick={() => {
                    if (onRecoveryResolved) void onRecoveryResolved();
                    else onCancel();
                  }}
                  disabled={retryingAssign}
                  className="rounded-md border border-red-300 bg-white px-3 py-1.5 text-xs font-medium text-red-700 hover:bg-red-50"
                >
                  Keep Parcel Without Route
                </button>
              </div>
            )}
          </div>
        )}

        {/* 9. Submit button */}
        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={saving || retryingAssign}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          {!recoveryParcel && (
            <button
              type="submit"
              disabled={saving}
              className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
            >
              {saving ? "Saving..." : isEdit ? "Save Changes" : "Add Parcel"}
            </button>
          )}
        </div>
      </form>
    </div>
  );
}
