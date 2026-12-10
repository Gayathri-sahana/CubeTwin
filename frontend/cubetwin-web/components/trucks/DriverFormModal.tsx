"use client";

import { useState, type FormEvent } from "react";
import { X } from "lucide-react";
import type {
  CreateDriverInput,
  DriverSummary,
  UpdateDriverInput,
} from "@/lib/types/driver";

type DriverFormModalProps = {
  driver: DriverSummary | null;
  onCreate: (input: CreateDriverInput) => Promise<void>;
  onUpdate: (id: string, input: UpdateDriverInput) => Promise<void>;
  onCancel: () => void;
};

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

export default function DriverFormModal({
  driver,
  onCreate,
  onUpdate,
  onCancel,
}: DriverFormModalProps) {
  const [fullName, setFullName] = useState(driver?.fullName ?? "");
  const [phoneNumber, setPhoneNumber] = useState(driver?.phoneNumber ?? "");
  const [drivingLicenceNumber, setDrivingLicenceNumber] = useState("");
  const [clearDrivingLicence, setClearDrivingLicence] = useState(false);
  const [licenceExpiryDate, setLicenceExpiryDate] = useState(
    driver?.licenceExpiryDate ?? ""
  );
  const [isActive, setIsActive] = useState(driver?.isActive ?? true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (saving) return;

    const trimmedName = fullName.trim();
    if (!trimmedName) {
      setError("Full name is required.");
      return;
    }

    setSaving(true);
    setError("");
    try {
      if (driver) {
        await onUpdate(driver.id, {
          fullName: trimmedName,
          phoneNumber: phoneNumber.trim() || null,
          drivingLicenceNumber: drivingLicenceNumber.trim() || null,
          licenceExpiryDate: licenceExpiryDate || null,
          clearDrivingLicence,
        });
      } else {
        await onCreate({
          fullName: trimmedName,
          phoneNumber: phoneNumber.trim() || null,
          drivingLicenceNumber: drivingLicenceNumber.trim() || null,
          licenceExpiryDate: licenceExpiryDate || null,
          isActive,
        });
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not save driver.");
      setSaving(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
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
        aria-label={driver ? "Edit driver" : "Register driver"}
        className="relative max-h-full w-full max-w-md overflow-y-auto rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              {driver ? `Edit Driver (${driver.driverCode})` : "Register Driver"}
            </h2>
            <p className="mt-0.5 text-xs text-slate-500">
              {driver
                ? "Update driver contact or licence details."
                : "A unique Driver ID (e.g. DRV-0001) will be auto-generated."}
            </p>
          </div>
          <button
            type="button"
            onClick={onCancel}
            disabled={saving}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close driver form"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="space-y-4">
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Full Name <span className="text-red-500">*</span>
            </span>
            <input
              type="text"
              required
              value={fullName}
              onChange={(e) => setFullName(e.target.value)}
              placeholder="e.g. Aarav Sharma"
              className={inputClass}
            />
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Phone Number (optional)
            </span>
            <input
              type="tel"
              value={phoneNumber}
              onChange={(e) => setPhoneNumber(e.target.value)}
              placeholder="+91 98765 43210"
              className={inputClass}
            />
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Driving Licence Number (optional)
            </span>
            <input
              type="text"
              value={drivingLicenceNumber}
              onChange={(e) => {
                setDrivingLicenceNumber(e.target.value);
                if (e.target.value) setClearDrivingLicence(false);
              }}
              placeholder={
                driver?.hasDrivingLicence
                  ? "Stored securely (enter new number to replace)"
                  : "Enter driving licence number"
              }
              className={inputClass}
            />
            {driver?.hasDrivingLicence && (
              <label className="mt-1.5 flex items-center gap-2 text-xs text-slate-600">
                <input
                  type="checkbox"
                  checked={clearDrivingLicence}
                  onChange={(e) => {
                    setClearDrivingLicence(e.target.checked);
                    if (e.target.checked) setDrivingLicenceNumber("");
                  }}
                />
                Remove stored driving licence number
              </label>
            )}
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Licence Expiry Date (optional)
            </span>
            <input
              type="date"
              value={licenceExpiryDate}
              onChange={(e) => setLicenceExpiryDate(e.target.value)}
              className={inputClass}
            />
          </label>

          {!driver && (
            <label className="flex items-center gap-2 text-sm text-slate-700">
              <input
                type="checkbox"
                checked={isActive}
                onChange={(e) => setIsActive(e.target.checked)}
              />
              Active driver (eligible for truck assignment)
            </label>
          )}
        </div>

        {error && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {error}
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
            {saving ? "Saving..." : driver ? "Save Changes" : "Register Driver"}
          </button>
        </div>
      </form>
    </div>
  );
}
