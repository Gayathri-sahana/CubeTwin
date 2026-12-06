"use client";

import { useState, type FormEvent, type ReactNode } from "react";
import { X } from "lucide-react";
import type { DriverSummary } from "@/lib/types/driver";
import { getSelectableDriversForTruck } from "@/lib/utils/driver-management";
import {
  truckStatuses,
  truckStatusLabels,
  type Truck,
  type TruckInput,
  type TruckStatus,
} from "@/lib/types/truck";

type TruckFormProps = {
  truck: Truck | null; // null = adding a new truck
  drivers?: DriverSummary[];
  // Sends the truck to the API. Throws an Error with a readable message on failure.
  onSave: (truck: TruckInput, assignedDriverId: string | null) => Promise<void>;
  onCancel: () => void;
};

type FormErrors = Partial<Record<string, string>>;

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

const truckTypeSuggestions = ["Van", "Box Truck", "Trailer"];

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
      <span className="mb-1 block text-sm font-medium text-slate-700">{label}</span>
      {children}
      {error && <span className="mt-1 block text-xs text-red-600">{error}</span>}
    </label>
  );
}

export default function TruckForm({ truck, drivers = [], onSave, onCancel }: TruckFormProps) {
  const [selectedDriverId, setSelectedDriverId] = useState(truck?.assignedDriverId ?? "");
  const selectableDrivers = getSelectableDriversForTruck(drivers, truck?.id);
  // Numbers are kept as strings while typing, then validated on save.
  const [truckCode, setTruckCode] = useState(truck?.truckCode ?? "");
  const [registrationNumber, setRegistrationNumber] = useState(truck?.registrationNumber ?? "");
  const [truckType, setTruckType] = useState(truck?.truckType ?? "");
  const [length, setLength] = useState(truck ? String(truck.lengthM) : "");
  const [width, setWidth] = useState(truck ? String(truck.widthM) : "");
  const [height, setHeight] = useState(truck ? String(truck.heightM) : "");
  const [capacity, setCapacity] = useState(truck ? String(truck.maxWeightCapacityKg) : "");
  const [status, setStatus] = useState<TruckStatus>(truck?.status ?? "Available");
  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");

  function isPositive(value: string) {
    const n = Number(value);
    return value.trim() !== "" && Number.isFinite(n) && n > 0;
  }

  // Only checks required fields and positive numbers.
  // Business rules (duplicates, capacity, assigned parcels) are enforced by the backend.
  function validate(): FormErrors {
    const e: FormErrors = {};
    if (!truckCode.trim()) e.truckCode = "Truck code is required.";
    else if (truckCode.trim().length > 20) e.truckCode = "Use 20 characters or fewer.";
    if (!registrationNumber.trim()) e.registrationNumber = "Registration number is required.";
    else if (registrationNumber.trim().length > 30) e.registrationNumber = "Use 30 characters or fewer.";
    if (!truckType.trim()) e.truckType = "Truck type is required.";
    else if (truckType.trim().length > 50) e.truckType = "Use 50 characters or fewer.";
    if (!isPositive(length)) e.length = "Enter a positive number.";
    if (!isPositive(width)) e.width = "Enter a positive number.";
    if (!isPositive(height)) e.height = "Enter a positive number.";
    if (!isPositive(capacity)) e.capacity = "Enter a positive number.";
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
      await onSave(
        {
          truckCode: truckCode.trim(),
          registrationNumber: registrationNumber.trim(),
          truckType: truckType.trim(),
          lengthM: Number(length),
          widthM: Number(width),
          heightM: Number(height),
          maxWeightCapacityKg: Number(capacity),
          status,
        },
        selectedDriverId ? selectedDriverId : null
      );
    } catch (error) {
      // Keep the form open so the user's input is not lost.
      setServerError(error instanceof Error ? error.message : "Could not save the truck.");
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
        aria-label={truck ? "Edit truck" : "Add truck"}
        className="relative max-h-full w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            {truck ? "Edit Truck" : "Add Truck"}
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
          <Field label="Truck code" error={errors.truckCode}>
            <input className={inputClass} value={truckCode} onChange={(e) => setTruckCode(e.target.value)} placeholder="TRK-104" />
          </Field>
          <Field label="Registration number" error={errors.registrationNumber}>
            <input className={inputClass} value={registrationNumber} onChange={(e) => setRegistrationNumber(e.target.value)} placeholder="TN-01-AB-1234" />
          </Field>
          <Field label="Truck type" error={errors.truckType}>
            <input className={inputClass} list="truck-type-options" value={truckType} onChange={(e) => setTruckType(e.target.value)} placeholder="Box Truck" />
            <datalist id="truck-type-options">
              {truckTypeSuggestions.map((t) => (
                <option key={t} value={t} />
              ))}
            </datalist>
          </Field>
          <Field label="Status">
            <select className={inputClass} value={status} onChange={(e) => setStatus(e.target.value as TruckStatus)}>
              {truckStatuses.map((s) => (
                <option key={s} value={s}>{truckStatusLabels[s]}</option>
              ))}
            </select>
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
          <div className="sm:col-span-2">
            <Field label="Maximum weight capacity (kg)" error={errors.capacity}>
              <input className={inputClass} type="number" min="0" step="any" value={capacity} onChange={(e) => setCapacity(e.target.value)} />
            </Field>
          </div>
          <div className="sm:col-span-2">
            <Field label="Assigned driver (1-to-1)">
              <select
                className={inputClass}
                value={selectedDriverId}
                onChange={(e) => setSelectedDriverId(e.target.value)}
                aria-label="Assigned driver"
              >
                <option value="">Unassigned</option>
                {selectableDrivers.map((d) => {
                  const isCurrent = truck?.assignedDriverId === d.id;
                  return (
                    <option key={d.id} value={d.id}>
                      {d.fullName} ({d.driverCode}){isCurrent ? " — Currently Assigned" : ""}
                    </option>
                  );
                })}
              </select>
              <span className="mt-1 block text-xs text-slate-500">
                Only active, unassigned drivers with valid licences are shown{truck?.assignedDriverName ? ` (plus current driver ${truck.assignedDriverName})` : ""}.
              </span>
            </Field>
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
            {saving ? "Saving..." : truck ? "Save Changes" : "Add Truck"}
          </button>
        </div>
      </form>
    </div>
  );
}
