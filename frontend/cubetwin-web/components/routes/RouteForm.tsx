"use client";

import { useEffect, useState, type FormEvent, type ReactNode } from "react";
import { Loader2, X } from "lucide-react";
import { getTrucks } from "@/lib/api/trucks";
import { truckStatusLabels, type Truck } from "@/lib/types/truck";
import {
  getAllowedRouteStatuses,
  routeStatusLabels,
  type RouteStatus,
  type RouteSummary,
  type UpdateRouteInput,
} from "@/lib/types/route";

type RouteFormProps = {
  route: RouteSummary | null; // null = creating a new route
  onSave: (input: UpdateRouteInput) => Promise<void>;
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
  children: ReactNode;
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

const initialRouteStatuses: RouteStatus[] = ["Planned", "InProgress"];

export default function RouteForm({ route, onSave, onCancel }: RouteFormProps) {
  const [routeCode, setRouteCode] = useState(route?.routeCode ?? "");
  const [routeName, setRouteName] = useState(route?.routeName ?? "");
  const [truckId, setTruckId] = useState(route?.truckId ?? "");
  const [status, setStatus] = useState<RouteStatus>(route?.status ?? "Planned");

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [trucksLoading, setTrucksLoading] = useState(true);
  const [trucksError, setTrucksError] = useState("");

  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");

  useEffect(() => {
    let cancelled = false;
    getTrucks()
      .then((data) => {
        if (!cancelled) {
          setTrucks(data);
          setTrucksError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setTrucksError(
            error instanceof Error ? error.message : "Could not load trucks.",
          );
        }
      })
      .finally(() => {
        if (!cancelled) setTrucksLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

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

  const statusOptions = route
    ? getAllowedRouteStatuses(route.status)
    : initialRouteStatuses;

  const assignedTruckInList =
    route !== null && trucks.some((t) => t.id === route.truckId);

  function validate(): FormErrors {
    const e: FormErrors = {};
    const code = routeCode.trim();
    const name = routeName.trim();
    if (!code) e.routeCode = "Route code is required.";
    else if (code.length > 20) e.routeCode = "Use 20 characters or fewer.";
    if (!name) e.routeName = "Route name is required.";
    else if (name.length > 100) e.routeName = "Use 100 characters or fewer.";
    if (!truckId) e.truckId = "Select a truck for this route.";
    return e;
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (saving) return;
    const found = validate();
    setErrors(found);
    setServerError("");
    if (Object.keys(found).length > 0) return;

    setSaving(true);
    try {
      await onSave({
        routeCode: routeCode.trim(),
        routeName: routeName.trim(),
        truckId,
        status,
      });
    } catch (error) {
      setServerError(
        error instanceof Error ? error.message : "Could not save the route.",
      );
      setSaving(false);
    }
  }

  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !saving && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="dialog"
        aria-modal="true"
        aria-label={route ? "Edit route" : "Create route"}
        className="relative max-h-full w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            {route ? "Edit Route" : "Create Route"}
          </h2>
          <button
            type="button"
            onClick={onCancel}
            disabled={saving}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close form"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Field label="Route code" error={errors.routeCode}>
            <input
              className={inputClass}
              value={routeCode}
              onChange={(e) => setRouteCode(e.target.value)}
              placeholder="RT-101"
            />
          </Field>

          <Field label="Status">
            <select
              className={inputClass}
              value={status}
              onChange={(e) => setStatus(e.target.value as RouteStatus)}
              disabled={saving || statusOptions.length <= 1}
            >
              {statusOptions.map((s) => (
                <option key={s} value={s}>
                  {routeStatusLabels[s]}
                </option>
              ))}
            </select>
          </Field>

          <div className="sm:col-span-2">
            <Field label="Route name" error={errors.routeName}>
              <input
                className={inputClass}
                value={routeName}
                onChange={(e) => setRouteName(e.target.value)}
                placeholder="Chennai North Morning Run"
              />
            </Field>
          </div>

          <div className="sm:col-span-2">
            <Field label="Assigned truck" error={errors.truckId}>
              <select
                className={`${inputClass} disabled:bg-slate-50 disabled:text-slate-500`}
                value={truckId}
                onChange={(e) => setTruckId(e.target.value)}
                disabled={trucksLoading || saving}
              >
                <option value="">
                  {trucksLoading ? "Loading trucks..." : "Select a truck"}
                </option>
                {route && !assignedTruckInList && (
                  <option value={route.truckId}>
                    {route.truck.truckCode} ({route.truck.registrationNumber}) — Current
                  </option>
                )}
                {trucks.map((t) => {
                  const isMaintenanceLocked =
                    t.status === "Maintenance" && route?.truckId !== t.id;
                  return (
                    <option
                      key={t.id}
                      value={t.id}
                      disabled={isMaintenanceLocked}
                    >
                      {t.truckCode} ({t.registrationNumber}) —{" "}
                      {truckStatusLabels[t.status]} ·{" "}
                      {t.maxWeightCapacityKg.toLocaleString()} kg max
                      {t.status === "Maintenance" ? " · Unavailable" : ""}
                      {route?.truckId === t.id ? " · Current" : ""}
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
                No trucks available yet. Add a truck in Truck Management first.
              </p>
            ) : null}
          </div>
        </div>

        {serverError && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={saving}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={saving || trucksLoading}
            className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {saving ? "Saving..." : route ? "Save Changes" : "Create Route"}
          </button>
        </div>
      </form>
    </div>
  );
}
