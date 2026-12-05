"use client";

import { useEffect, useState, type FormEvent } from "react";
import { Loader2, X } from "lucide-react";
import { parcelStatuses, type Parcel, type ParcelInput, type ParcelStatus } from "@/lib/types/parcel";
import { getTrucks } from "@/lib/api/trucks";
import { truckStatusLabels, type Truck } from "@/lib/types/truck";

type ParcelFormProps = {
  parcel: Parcel | null; // null = adding a new parcel
  existingParcels: Parcel[];
  // Sends the parcel to the API. Throws an Error with a readable message on failure.
  onSave: (parcel: ParcelInput) => Promise<void>;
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
  onCancel,
}: ParcelFormProps) {
  // Numbers are kept as strings while typing, then validated on save.
  const [trackingNumber, setTrackingNumber] = useState(parcel?.trackingNumber ?? "");
  const [destination, setDestination] = useState(parcel?.destination ?? "");
  const [length, setLength] = useState(parcel ? String(parcel.lengthM) : "");
  const [width, setWidth] = useState(parcel ? String(parcel.widthM) : "");
  const [height, setHeight] = useState(parcel ? String(parcel.heightM) : "");
  const [weight, setWeight] = useState(parcel ? String(parcel.weightKg) : "");
  const [sequence, setSequence] = useState(parcel ? String(parcel.deliverySequence) : "");
  const [fragile, setFragile] = useState(parcel?.fragile ?? false);
  const [status, setStatus] = useState<ParcelStatus>(parcel?.status ?? "Received");
  const [truckId, setTruckId] = useState(parcel?.truckId ?? "");
  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [trucksLoading, setTrucksLoading] = useState(true);
  const [trucksError, setTrucksError] = useState("");
  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");

  // Load trucks from the backend API whenever the form opens.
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

  const assignedTruckCode = parcel?.truckId ?? null;
  const assignedTruckInList =
    assignedTruckCode !== null &&
    trucks.some((t) => t.truckCode === assignedTruckCode);
  const selectedTruck = trucks.find((t) => t.truckCode === truckId) ?? null;

  function formatTruckOption(truck: Truck) {
    const statusLabel = truckStatusLabels[truck.status];
    const remaining = `${truck.remainingWeight.toLocaleString()} kg remaining`;
    const isCurrent = assignedTruckCode !== null && truck.truckCode === assignedTruckCode;
    return `${truck.truckCode} (${truck.registrationNumber}) — ${statusLabel} · ${remaining}${isCurrent ? " · Current" : ""}`;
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
    if (!destination.trim()) e.destination = "Destination is required.";
    if (!isPositive(length)) e.length = "Enter a positive number.";
    if (!isPositive(width)) e.width = "Enter a positive number.";
    if (!isPositive(height)) e.height = "Enter a positive number.";
    if (!isPositive(weight)) e.weight = "Enter a positive number.";
    if (!isPositive(sequence) || !Number.isInteger(Number(sequence))) {
      e.sequence = "Enter a positive whole number.";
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
        trackingNumber: trackingNumber.trim(),
        destination: destination.trim(),
        lengthM: Number(length),
        widthM: Number(width),
        heightM: Number(height),
        weightKg: Number(weight),
        deliverySequence: Number(sequence),
        fragile,
        status,
        truckId: truckId || null,
      });
    } catch (error) {
      // Keep the form open so the user's input is not lost.
      setServerError(error instanceof Error ? error.message : "Could not save the parcel.");
      setSaving(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-slate-900/50" onClick={() => !saving && onCancel()} aria-hidden="true" />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="dialog"
        aria-modal="true"
        aria-label={parcel ? "Edit parcel" : "Add parcel"}
        className="relative max-h-full w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            {parcel ? "Edit Parcel" : "Add Parcel"}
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

        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Field label="Tracking number" error={errors.trackingNumber}>
            <input className={inputClass} value={trackingNumber} onChange={(e) => setTrackingNumber(e.target.value)} placeholder="CT-1011" />
          </Field>
          <Field label="Destination" error={errors.destination}>
            <input className={inputClass} value={destination} onChange={(e) => setDestination(e.target.value)} />
          </Field>
          <div className="grid grid-cols-3 gap-2 sm:col-span-2">
            <Field label="Length (m)" error={errors.length}>
              <input className={inputClass} type="number" min="0" step="any" value={length} onChange={(e) => setLength(e.target.value)} />
            </Field>
            <Field label="Width (m)" error={errors.width}>
              <input className={inputClass} type="number" min="0" step="any" value={width} onChange={(e) => setWidth(e.target.value)} />
            </Field>
            <Field label="Height (m)" error={errors.height}>
              <input className={inputClass} type="number" min="0" step="any" value={height} onChange={(e) => setHeight(e.target.value)} />
            </Field>
          </div>
          <Field label="Weight (kg)" error={errors.weight}>
            <input className={inputClass} type="number" min="0" step="any" value={weight} onChange={(e) => setWeight(e.target.value)} />
          </Field>
          <Field label="Delivery sequence" error={errors.sequence}>
            <input className={inputClass} type="number" min="1" step="1" value={sequence} onChange={(e) => setSequence(e.target.value)} />
          </Field>
          <Field label="Status">
            <select className={inputClass} value={status} onChange={(e) => setStatus(e.target.value as ParcelStatus)}>
              {parcelStatuses.map((s) => (
                <option key={s} value={s}>{s}</option>
              ))}
            </select>
          </Field>
          <label className="flex items-center gap-2 self-end pb-2.5 text-sm text-slate-700">
            <input type="checkbox" checked={fragile} onChange={(e) => setFragile(e.target.checked)} className="h-4 w-4 rounded border-slate-300" />
            Fragile parcel
          </label>
          <div className="sm:col-span-2">
            <Field label="Truck assignment">
              <select
                className={`${inputClass} disabled:bg-slate-50 disabled:text-slate-500`}
                value={truckId}
                onChange={(e) => setTruckId(e.target.value)}
                disabled={trucksLoading || saving}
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
              <div role="alert" className="mt-1.5 flex items-center justify-between gap-2 text-xs text-red-600">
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
                  {selectedTruck.truckType} · Status: {truckStatusLabels[selectedTruck.status]} · Remaining capacity: {selectedTruck.remainingWeight.toLocaleString()} kg (of {selectedTruck.maxWeightCapacityKg.toLocaleString()} kg max)
                </p>
                {selectedTruck.status === "Maintenance" && status !== "Delivered" && (
                  <p className="font-medium text-amber-700">
                    This truck is in Maintenance and cannot be assigned active parcels. Choose an Available truck or leave unassigned.
                  </p>
                )}
              </div>
            ) : null}
          </div>
        </div>

        {serverError && (
          <p role="alert" className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700">
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button type="button" onClick={onCancel} disabled={saving} className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60">
            Cancel
          </button>
          <button type="submit" disabled={saving} className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60">
            {saving ? "Saving..." : parcel ? "Save Changes" : "Add Parcel"}
          </button>
        </div>
      </form>
    </div>
  );
}
