"use client";

import { useState } from "react";
import {
  AlertCircle,
  Eye,
  Link2,
  Loader2,
  Pencil,
  Plus,
  Search,
  Unlink,
  UserCheck,
  UserX,
} from "lucide-react";
import type {
  DriverAssignmentHistoryItem,
  DriverAvailabilityStatus,
  DriverSummary,
} from "@/lib/types/driver";
import type { Truck } from "@/lib/types/truck";
import {
  filterDrivers,
  getDriverAvailabilityBadge,
  getLicenceStatusBadge,
  getSelectableDriversForTruck,
} from "@/lib/utils/driver-management";

type DriversTabProps = {
  drivers: DriverSummary[];
  loading: boolean;
  error: string;
  canManage?: boolean;
  onRetry: () => void;
  onOpenRegister: () => void;
  onOpenEdit: (driver: DriverSummary) => void;
  onOpenProfile: (driverId: string) => void;
  onToggleActive: (driver: DriverSummary) => Promise<void>;
  onReleaseAssignment: (assignmentId: string) => Promise<void>;
};

export function DriversTabPanel({
  drivers,
  loading,
  error,
  canManage = true,
  onRetry,
  onOpenRegister,
  onOpenEdit,
  onOpenProfile,
  onToggleActive,
  onReleaseAssignment,
}: DriversTabProps) {
  const [search, setSearch] = useState("");
  const [availabilityFilter, setAvailabilityFilter] = useState<
    DriverAvailabilityStatus | "All"
  >("All");
  const [busyDriverId, setBusyDriverId] = useState<string | null>(null);
  const [actionError, setActionError] = useState("");

  const visibleDrivers = filterDrivers(drivers, availabilityFilter, search);

  async function handleToggle(driver: DriverSummary) {
    if (busyDriverId) return;
    setBusyDriverId(driver.id);
    setActionError("");
    try {
      await onToggleActive(driver);
    } catch (err) {
      setActionError(err instanceof Error ? err.message : "Could not update driver status.");
    } finally {
      setBusyDriverId(null);
    }
  }

  async function handleRelease(driver: DriverSummary) {
    if (!driver.currentAssignment || busyDriverId) return;
    setBusyDriverId(driver.id);
    setActionError("");
    try {
      await onReleaseAssignment(driver.currentAssignment.assignmentId);
    } catch (err) {
      setActionError(err instanceof Error ? err.message : "Could not release assignment.");
    } finally {
      setBusyDriverId(null);
    }
  }

  return (
    <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <div className="mb-4 flex flex-col gap-3 md:flex-row md:items-center">
        <div className="relative flex-1">
          <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
          <input
            type="search"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search by Driver ID, name, phone, or assigned truck"
            aria-label="Search drivers"
            className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
          />
        </div>
        <select
          value={availabilityFilter}
          onChange={(e) =>
            setAvailabilityFilter(e.target.value as DriverAvailabilityStatus | "All")
          }
          aria-label="Filter drivers by availability"
          className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
        >
          <option value="All">All availability</option>
          <option value="Available">Available</option>
          <option value="Assigned">Assigned</option>
          <option value="Inactive">Inactive</option>
        </select>
        <p className="shrink-0 text-sm text-slate-500">
          {loading ? "Loading..." : `${visibleDrivers.length} of ${drivers.length} drivers`}
        </p>
      </div>

      {actionError && (
        <div
          role="alert"
          className="mb-4 flex items-center gap-2 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
        >
          <AlertCircle className="h-4 w-4 shrink-0" />
          {actionError}
        </div>
      )}

      {loading ? (
        <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading drivers...
        </div>
      ) : error ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-6 w-6 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-800">Could not load drivers</p>
          <p className="mt-1 max-w-md text-sm text-red-700">{error}</p>
          <button
            type="button"
            onClick={onRetry}
            className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
          >
            Try again
          </button>
        </div>
      ) : drivers.length === 0 ? (
        <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
          <p className="text-sm font-medium text-slate-700">No drivers registered yet</p>
          <p className="mt-1 text-sm text-slate-500">
            {canManage
              ? "Register your fleet drivers to assign them 1-to-1 to trucks."
              : "No fleet drivers have been registered yet."}
          </p>
          {canManage && (
            <button
              type="button"
              onClick={onOpenRegister}
              className="mt-4 inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
            >
              <Plus className="h-4 w-4" />
              Register Driver
            </button>
          )}
        </div>
      ) : visibleDrivers.length === 0 ? (
        <div className="flex min-h-40 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
          <p className="text-sm font-medium text-slate-700">No drivers match your filters</p>
        </div>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[920px] text-left text-sm">
            <thead>
              <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                <th className="py-2 pr-4 font-medium">Driver ID</th>
                <th className="py-2 pr-4 font-medium">Full Name</th>
                <th className="py-2 pr-4 font-medium">Phone</th>
                <th className="py-2 pr-4 font-medium">Licence Status</th>
                <th className="py-2 pr-4 font-medium">Availability</th>
                <th className="py-2 pr-4 font-medium">Assigned Truck</th>
                <th className="py-2 text-right font-medium">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {visibleDrivers.map((d) => {
                const availBadge = getDriverAvailabilityBadge(d.availabilityStatus);
                const licenceBadge = getLicenceStatusBadge(d.licenceStatus);
                const isBusy = busyDriverId === d.id;
                return (
                  <tr key={d.id} className="hover:bg-slate-50">
                    <td className="whitespace-nowrap py-3 pr-4">
                      <button
                        type="button"
                        onClick={() => onOpenProfile(d.id)}
                        className="font-mono font-medium text-blue-600 hover:underline"
                      >
                        {d.driverCode}
                      </button>
                    </td>
                    <td className="py-3 pr-4 font-medium text-slate-900">{d.fullName}</td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-600">
                      {d.phoneNumber || "–"}
                    </td>
                    <td className="py-3 pr-4">
                      <span
                        className={`inline-flex rounded-full border px-2.5 py-0.5 text-xs font-medium ${licenceBadge.className}`}
                      >
                        {licenceBadge.label}
                      </span>
                    </td>
                    <td className="py-3 pr-4">
                      <span
                        className={`inline-flex rounded-full border px-2.5 py-0.5 text-xs font-medium ${availBadge.className}`}
                      >
                        {availBadge.label}
                      </span>
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {d.currentAssignment ? (
                        <span>
                          <span className="font-medium text-slate-900">
                            {d.currentAssignment.truckCode}
                          </span>{" "}
                          <span className="text-xs text-slate-500">
                            ({d.currentAssignment.registrationNumber})
                          </span>
                        </span>
                      ) : (
                        <span className="text-slate-400">Unassigned</span>
                      )}
                    </td>
                    <td className="py-3">
                      <div className="flex justify-end gap-1">
                        <button
                          type="button"
                          onClick={() => onOpenProfile(d.id)}
                          className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                          aria-label={`View profile for ${d.driverCode}`}
                        >
                          <Eye className="h-4 w-4" />
                        </button>
                        {canManage && (
                          <>
                            <button
                              type="button"
                              onClick={() => onOpenEdit(d)}
                              className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                              aria-label={`Edit ${d.driverCode}`}
                            >
                              <Pencil className="h-4 w-4" />
                            </button>
                            {d.currentAssignment && (
                              <button
                                type="button"
                                disabled={isBusy}
                                onClick={() => handleRelease(d)}
                                className="rounded-md p-1.5 text-amber-600 hover:bg-amber-50 disabled:opacity-50"
                                aria-label={`Release assignment for ${d.driverCode}`}
                                title="Release truck assignment"
                              >
                                <Unlink className="h-4 w-4" />
                              </button>
                            )}
                            <button
                              type="button"
                              disabled={isBusy}
                              onClick={() => handleToggle(d)}
                              className={`rounded-md p-1.5 disabled:opacity-50 ${
                                d.isActive
                                  ? "text-slate-500 hover:bg-red-50 hover:text-red-600"
                                  : "text-emerald-600 hover:bg-emerald-50"
                              }`}
                              aria-label={
                                d.isActive
                                  ? `Deactivate ${d.driverCode}`
                                  : `Activate ${d.driverCode}`
                              }
                              title={d.isActive ? "Deactivate driver" : "Activate driver"}
                            >
                              {d.isActive ? (
                                <UserX className="h-4 w-4" />
                              ) : (
                                <UserCheck className="h-4 w-4" />
                              )}
                            </button>
                          </>
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

type AssignmentsTabProps = {
  trucks: Truck[];
  drivers: DriverSummary[];
  history: DriverAssignmentHistoryItem[];
  loading: boolean;
  canManage?: boolean;
  onAssign: (driverId: string, truckId: string) => Promise<void>;
  onRelease: (assignmentId: string) => Promise<void>;
};

export function AssignmentsTabPanel({
  trucks,
  drivers,
  history,
  loading,
  canManage = true,
  onAssign,
  onRelease,
}: AssignmentsTabProps) {
  const unassignedTrucks = trucks.filter((t) => !t.assignedDriverId);
  const availableDrivers = getSelectableDriversForTruck(drivers, null);

  const [selectedTruckId, setSelectedTruckId] = useState("");
  const [selectedDriverId, setSelectedDriverId] = useState("");
  const [assigning, setAssigning] = useState(false);
  const [releasingId, setReleasingId] = useState<string | null>(null);
  const [error, setError] = useState("");

  async function handleAssign() {
    if (!selectedTruckId || !selectedDriverId || assigning) return;
    setAssigning(true);
    setError("");
    try {
      await onAssign(selectedDriverId, selectedTruckId);
      setSelectedTruckId("");
      setSelectedDriverId("");
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not assign driver.");
    } finally {
      setAssigning(false);
    }
  }

  async function handleRelease(assignmentId: string) {
    if (releasingId) return;
    setReleasingId(assignmentId);
    setError("");
    try {
      await onRelease(assignmentId);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not release assignment.");
    } finally {
      setReleasingId(null);
    }
  }

  return (
    <div className="space-y-6">
      {canManage && (
        <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
          <h2 className="text-sm font-semibold text-slate-900">
            Assign Driver to Truck (1-to-1)
          </h2>
          <p className="mt-1 text-xs text-slate-500">
            Only unassigned trucks and active, unassigned drivers with non-expired licences can be paired.
          </p>

          <div className="mt-4 grid grid-cols-1 gap-3 md:grid-cols-3">
            <select
              value={selectedTruckId}
              onChange={(e) => setSelectedTruckId(e.target.value)}
              aria-label="Select unassigned truck"
              className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            >
              <option value="">Select unassigned truck...</option>
              {unassignedTrucks.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.truckCode} — {t.registrationNumber} ({t.truckType})
                </option>
              ))}
            </select>

            <select
              value={selectedDriverId}
              onChange={(e) => setSelectedDriverId(e.target.value)}
              aria-label="Select available driver"
              className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            >
              <option value="">Select available driver...</option>
              {availableDrivers.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.fullName} ({d.driverCode})
                </option>
              ))}
            </select>

            <button
              type="button"
              disabled={!selectedTruckId || !selectedDriverId || assigning}
              onClick={handleAssign}
              className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-50"
            >
              <Link2 className="h-4 w-4" />
              {assigning ? "Assigning..." : "Assign Driver"}
            </button>
          </div>

          {error && (
            <p
              role="alert"
              className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
            >
              {error}
            </p>
          )}
        </section>
      )}

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex items-center justify-between">
          <div>
            <h2 className="text-sm font-semibold text-slate-900">Assignment History</h2>
            <p className="mt-0.5 text-xs text-slate-500">
              Complete audit log of active and released truck-driver pairings.
            </p>
          </div>
          <span className="text-xs font-medium text-slate-500">
            {history.length} record{history.length === 1 ? "" : "s"}
          </span>
        </div>

        {loading ? (
          <div className="flex min-h-40 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading assignment history...
          </div>
        ) : history.length === 0 ? (
          <div className="flex min-h-40 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No assignments yet</p>
            <p className="mt-1 text-sm text-slate-500">
              {canManage
                ? "Assign a driver to a truck above to create the first record."
                : "No truck-driver assignment records exist yet."}
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[820px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Driver</th>
                  <th className="py-2 pr-4 font-medium">Truck</th>
                  <th className="py-2 pr-4 font-medium">Assigned At</th>
                  <th className="py-2 pr-4 font-medium">Released At</th>
                  <th className="py-2 pr-4 font-medium">Status</th>
                  {canManage && <th className="py-2 text-right font-medium">Action</th>}
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {history.map((item) => (
                  <tr key={item.id} className="hover:bg-slate-50">
                    <td className="py-3 pr-4">
                      <span className="font-medium text-slate-900">{item.driverName}</span>{" "}
                      <span className="font-mono text-xs text-slate-500">
                        ({item.driverCode})
                      </span>
                    </td>
                    <td className="py-3 pr-4 text-slate-700">
                      <span className="font-medium text-slate-900">{item.truckCode}</span>{" "}
                      <span className="text-xs text-slate-500">
                        ({item.registrationNumber})
                      </span>
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-600">
                      {new Date(item.assignedAtUtc).toLocaleString()}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-600">
                      {item.releasedAtUtc
                        ? new Date(item.releasedAtUtc).toLocaleString()
                        : "–"}
                    </td>
                    <td className="py-3 pr-4">
                      <span
                        className={`inline-flex rounded-full border px-2.5 py-0.5 text-xs font-medium ${
                          item.isActive
                            ? "border-blue-200 bg-blue-50 text-blue-700"
                            : "border-slate-200 bg-slate-100 text-slate-600"
                        }`}
                      >
                        {item.isActive ? "Active" : "Released"}
                      </span>
                    </td>
                    {canManage && (
                      <td className="py-3 text-right">
                        {item.isActive ? (
                          <button
                            type="button"
                            disabled={releasingId === item.id}
                            onClick={() => handleRelease(item.id)}
                            className="inline-flex items-center gap-1 rounded-lg border border-amber-300 bg-amber-50 px-2.5 py-1 text-xs font-medium text-amber-800 hover:bg-amber-100 disabled:opacity-50"
                          >
                            <Unlink className="h-3.5 w-3.5" />
                            {releasingId === item.id ? "Releasing..." : "Release"}
                          </button>
                        ) : (
                          <span className="text-xs text-slate-400">Closed</span>
                        )}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
