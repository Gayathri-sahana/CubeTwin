"use client";

import { useState, type FormEvent, type ReactNode } from "react";
import { X } from "lucide-react";
import {
  getAllowedStopStatuses,
  routeStopStatusLabels,
  type RouteStop,
  type RouteStopStatus,
  type UpdateRouteStopInput,
} from "@/lib/types/route";

type RouteStopFormProps = {
  stop: RouteStop | null; // null = adding a new stop
  defaultSequenceNumber: number;
  onSave: (input: UpdateRouteStopInput) => Promise<void>;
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

// Converts an ISO timestamp to a local datetime-local input value (YYYY-MM-DDTHH:mm).
function toLocalInputValue(iso: string | null | undefined): string {
  if (!iso) return "";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "";
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function toIsoOrNull(localValue: string): string | null {
  if (!localValue.trim()) return null;
  const date = new Date(localValue);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
}

const initialStopStatuses: RouteStopStatus[] = ["Pending", "Arrived"];

export default function RouteStopForm({
  stop,
  defaultSequenceNumber,
  onSave,
  onCancel,
}: RouteStopFormProps) {
  const [stopName, setStopName] = useState(stop?.stopName ?? "");
  const [destination, setDestination] = useState(stop?.destination ?? "");
  const [address, setAddress] = useState(stop?.address ?? "");
  const [sequenceNumber, setSequenceNumber] = useState(
    String(stop?.sequenceNumber ?? defaultSequenceNumber),
  );
  const [status, setStatus] = useState<RouteStopStatus>(
    stop?.status ?? "Pending",
  );
  const [estimatedArrival, setEstimatedArrival] = useState(
    toLocalInputValue(stop?.estimatedArrival),
  );
  const [actualArrival, setActualArrival] = useState(
    toLocalInputValue(stop?.actualArrival),
  );

  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");

  const statusOptions = stop
    ? getAllowedStopStatuses(stop.status)
    : initialStopStatuses;

  function validate(): FormErrors {
    const e: FormErrors = {};
    if (!stopName.trim()) e.stopName = "Stop name is required.";
    else if (stopName.trim().length > 100) e.stopName = "Use 100 characters or fewer.";

    if (!destination.trim()) e.destination = "Destination is required.";
    else if (destination.trim().length > 200) e.destination = "Use 200 characters or fewer.";

    if (address.trim().length > 300) e.address = "Use 300 characters or fewer.";

    const seq = Number(sequenceNumber);
    if (
      sequenceNumber.trim() === "" ||
      !Number.isInteger(seq) ||
      seq < 1
    ) {
      e.sequenceNumber = "Enter a positive whole number (1 or more).";
    }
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
        stopName: stopName.trim(),
        destination: destination.trim(),
        address: address.trim() ? address.trim() : null,
        sequenceNumber: Number(sequenceNumber),
        status,
        estimatedArrival: toIsoOrNull(estimatedArrival),
        actualArrival: toIsoOrNull(actualArrival),
      });
    } catch (error) {
      setServerError(
        error instanceof Error ? error.message : "Could not save the stop.",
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
        aria-label={stop ? "Edit stop" : "Add stop"}
        className="relative max-h-full w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            {stop ? "Edit Stop" : "Add Stop"}
          </h2>
          <button
            type="button"
            onClick={onCancel}
            disabled={saving}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close stop form"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Field label="Stop name" error={errors.stopName}>
            <input
              className={inputClass}
              value={stopName}
              onChange={(e) => setStopName(e.target.value)}
              placeholder="Ambattur Hub"
            />
          </Field>

          <Field label="Destination" error={errors.destination}>
            <input
              className={inputClass}
              value={destination}
              onChange={(e) => setDestination(e.target.value)}
              placeholder="Ambattur Industrial Estate"
            />
          </Field>

          <div className="sm:col-span-2">
            <Field label="Address (optional)" error={errors.address}>
              <input
                className={inputClass}
                value={address}
                onChange={(e) => setAddress(e.target.value)}
                placeholder="Plot 14, 2nd Main Road, Ambattur"
              />
            </Field>
          </div>

          <Field label="Sequence number" error={errors.sequenceNumber}>
            <input
              className={inputClass}
              type="number"
              min="1"
              step="1"
              value={sequenceNumber}
              onChange={(e) => setSequenceNumber(e.target.value)}
            />
          </Field>

          <Field label="Status">
            <select
              className={inputClass}
              value={status}
              onChange={(e) => setStatus(e.target.value as RouteStopStatus)}
              disabled={saving || statusOptions.length <= 1}
            >
              {statusOptions.map((s) => (
                <option key={s} value={s}>
                  {routeStopStatusLabels[s]}
                </option>
              ))}
            </select>
          </Field>

          <Field label="Estimated arrival (optional)">
            <input
              className={inputClass}
              type="datetime-local"
              value={estimatedArrival}
              onChange={(e) => setEstimatedArrival(e.target.value)}
            />
          </Field>

          <Field label="Actual arrival (optional)">
            <input
              className={inputClass}
              type="datetime-local"
              value={actualArrival}
              onChange={(e) => setActualArrival(e.target.value)}
            />
          </Field>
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
            disabled={saving}
            className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {saving ? "Saving..." : stop ? "Save Changes" : "Add Stop"}
          </button>
        </div>
      </form>
    </div>
  );
}
