"use client";

import { useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  CheckCircle2,
  Eye,
  Loader2,
  Pencil,
  Plus,
  Search,
  Trash2,
  Truck as TruckIcon,
  Wrench,
  CircleCheck,
  Route,
  type LucideIcon,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import { createTruck, deleteTruck, getTrucks, updateTruck } from "@/lib/api/trucks";
import {
  truckStatuses,
  truckStatusLabels,
  type Truck,
  type TruckInput,
  type TruckStatus,
} from "@/lib/types/truck";
import { formatDimensionsM } from "@/lib/utils/units";
import TruckCapacityBar from "@/components/trucks/TruckCapacityBar";
import TruckDetails from "@/components/trucks/TruckDetails";
import TruckForm from "@/components/trucks/TruckForm";
import TruckStatusBadge from "@/components/trucks/TruckStatusBadge";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

export default function TrucksPage() {
  const { user } = useAuth();
  const canManageTrucks = isSupervisorOrAdmin(user);

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<TruckStatus | "All">("All");

  const [formOpen, setFormOpen] = useState(false);
  const [editingTruck, setEditingTruck] = useState<Truck | null>(null);
  const [viewingTruck, setViewingTruck] = useState<Truck | null>(null);
  const [deletingTruck, setDeletingTruck] = useState<Truck | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState("");

  // Fetches trucks from the backend API.
  async function loadTrucks() {
    try {
      setTrucks(await getTrucks());
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load trucks."));
    } finally {
      setLoading(false);
    }
  }

  // Load fleet data when the page opens.
  useEffect(() => {
    let cancelled = false;
    getTrucks()
      .then((data) => {
        if (!cancelled) setTrucks(data);
      })
      .catch((error) => {
        if (!cancelled) setLoadError(errorText(error, "Could not load trucks."));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  function retryLoad() {
    setLoading(true);
    loadTrucks();
  }

  function showSuccess(message: string) {
    setSuccessMessage(message);
    if (successTimer.current) clearTimeout(successTimer.current);
    successTimer.current = setTimeout(() => setSuccessMessage(""), 5000);
  }

  const query = search.trim().toLowerCase();
  const visibleTrucks = trucks.filter((t) => {
    const matchesSearch =
      query === "" ||
      t.truckCode.toLowerCase().includes(query) ||
      t.registrationNumber.toLowerCase().includes(query);
    const matchesStatus = statusFilter === "All" || t.status === statusFilter;
    return matchesSearch && matchesStatus;
  });
  const filtersActive = query !== "" || statusFilter !== "All";

  function clearFilters() {
    setSearch("");
    setStatusFilter("All");
  }

  function openAddForm() {
    if (!canManageTrucks) return;
    setEditingTruck(null);
    setFormOpen(true);
  }

  function openEditForm(truck: Truck) {
    if (!canManageTrucks) return;
    setEditingTruck(truck);
    setFormOpen(true);
  }

  function closeForm() {
    setFormOpen(false);
    setEditingTruck(null);
  }

  // Called by the form. If this throws, the form stays open and shows the error.
  // Driver assignments are managed on /drivers and are never touched here.
  async function saveTruck(input: TruckInput) {
    if (editingTruck) {
      await updateTruck(editingTruck.id, input);
      showSuccess(`Truck ${input.truckCode.toUpperCase()} updated.`);
    } else {
      await createTruck(input);
      showSuccess(`Truck ${input.truckCode.toUpperCase()} added.`);
    }
    closeForm();
    await loadTrucks();
  }

  function askDelete(truck: Truck) {
    if (!canManageTrucks) return;
    setDeleteError("");
    setDeletingTruck(truck);
  }

  async function confirmDelete() {
    if (!deletingTruck || deleting) return;
    setDeleting(true);
    setDeleteError("");
    try {
      await deleteTruck(deletingTruck.id);
      showSuccess(`Truck ${deletingTruck.truckCode} deleted.`);
      setDeletingTruck(null);
      await loadTrucks();
    } catch (error) {
      // e.g. 409 when parcels are still assigned. The truck stays in the list.
      setDeleteError(errorText(error, "Could not delete the truck."));
    } finally {
      setDeleting(false);
    }
  }

  const summaryCards: { title: string; value: number; icon: LucideIcon }[] = [
    { title: "Total Trucks", value: trucks.length, icon: TruckIcon },
    { title: "Available Trucks", value: trucks.filter((t) => t.status === "Available").length, icon: CircleCheck },
    { title: "Trucks In Use", value: trucks.filter((t) => t.status === "InUse").length, icon: Route },
    { title: "Under Maintenance", value: trucks.filter((t) => t.status === "Maintenance").length, icon: Wrench },
  ];

  const countText = loading
    ? "Loading..."
    : visibleTrucks.length === trucks.length
      ? `${trucks.length} trucks`
      : `${visibleTrucks.length} of ${trucks.length} trucks`;

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">Truck Management</h1>
          <p className="mt-1 text-sm text-slate-500">
            Register and manage fleet trucks, specifications, capacity and availability.
          </p>
        </div>
        {canManageTrucks ? (
          <button
            type="button"
            onClick={openAddForm}
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
          >
            <Plus className="h-4 w-4" />
            Add Truck
          </button>
        ) : (
          <span
            className="inline-flex items-center gap-1.5 rounded-full border border-slate-200 bg-slate-100 px-3 py-1.5 text-xs font-medium text-slate-600"
            title="Supervisors and Administrators can add, edit, or delete trucks."
          >
            <Eye className="h-3.5 w-3.5 text-slate-500" />
            View only
          </span>
        )}
      </section>

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {summaryCards.map(({ title, value, icon: Icon }) => (
          <div key={title} className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
            <div className="flex items-start justify-between">
              <p className="text-sm font-medium text-slate-500">{title}</p>
              <div className="rounded-lg bg-blue-50 p-2 text-blue-600">
                <Icon className="h-5 w-5" />
              </div>
            </div>
            <p className="mt-3 text-2xl font-semibold text-slate-900">
              {loading || loadError ? "–" : value}
            </p>
          </div>
        ))}
      </section>

      {successMessage && (
        <div role="status" className="flex items-center gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800">
          <CheckCircle2 className="h-4 w-4 shrink-0" />
          {successMessage}
        </div>
      )}

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex flex-col gap-3 md:flex-row md:items-center">
          <div className="relative flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
            <input
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search by truck code or registration number"
              aria-label="Search trucks"
              className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value as TruckStatus | "All")}
            aria-label="Filter by status"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
          >
            <option value="All">All statuses</option>
            {truckStatuses.map((s) => (
              <option key={s} value={s}>{truckStatusLabels[s]}</option>
            ))}
          </select>
          {filtersActive && (
            <button
              type="button"
              onClick={clearFilters}
              className="shrink-0 rounded-lg border border-slate-300 px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
            >
              Clear filters
            </button>
          )}
          <p className="shrink-0 text-sm text-slate-500">{countText}</p>
        </div>

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading trucks...
          </div>
        ) : loadError ? (
          <div role="alert" className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center">
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">Could not load trucks</p>
            <p className="mt-1 max-w-md text-sm text-red-700">{loadError}</p>
            <button
              type="button"
              onClick={retryLoad}
              className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
            >
              Try again
            </button>
          </div>
        ) : trucks.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No trucks yet</p>
            <p className="mt-1 text-sm text-slate-500">
              {canManageTrucks
                ? "Add your first truck to get started."
                : "No fleet trucks have been added yet."}
            </p>
            {canManageTrucks && (
              <button
                type="button"
                onClick={openAddForm}
                className="mt-4 inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
              >
                <Plus className="h-4 w-4" />
                Add Truck
              </button>
            )}
          </div>
        ) : visibleTrucks.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No trucks found</p>
            <p className="mt-1 text-sm text-slate-500">Try a different search term or status filter.</p>
            <button
              type="button"
              onClick={clearFilters}
              className="mt-4 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
            >
              Clear filters
            </button>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[1040px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Truck Code</th>
                  <th className="py-2 pr-4 font-medium">Registration</th>
                  <th className="py-2 pr-4 font-medium">Type</th>
                  <th className="py-2 pr-4 font-medium">Dimensions (L × W × H)</th>
                  <th className="py-2 pr-4 font-medium">Capacity</th>
                  <th className="py-2 pr-4 font-medium">Assigned Driver</th>
                  <th className="py-2 pr-4 font-medium">Parcels</th>
                  <th className="py-2 pr-4 font-medium">Status</th>
                  <th className="py-2 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {visibleTrucks.map((t) => (
                  <tr key={t.id} className="hover:bg-slate-50">
                    <td className="whitespace-nowrap py-3 pr-4">
                      <button
                        type="button"
                        onClick={() => setViewingTruck(t)}
                        className="font-medium text-blue-600 hover:underline"
                      >
                        {t.truckCode}
                      </button>
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">{t.registrationNumber}</td>
                    <td className="py-3 pr-4 text-slate-700">{t.truckType}</td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {formatDimensionsM(t.lengthM, t.widthM, t.heightM)}
                    </td>
                    <td className="py-3 pr-4">
                      <TruckCapacityBar
                        assignedWeight={t.assignedWeight}
                        maxWeightCapacity={t.maxWeightCapacityKg}
                        remainingWeight={t.remainingWeight}
                        compact
                      />
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {t.assignedDriverName ? (
                        <div>
                          <span className="font-medium text-slate-900">
                            {t.assignedDriverName}
                          </span>{" "}
                          <span className="font-mono text-xs text-slate-500">
                            ({t.assignedDriverCode})
                          </span>
                        </div>
                      ) : (
                        <span className="text-xs text-slate-400">Unassigned</span>
                      )}
                    </td>
                    <td className="py-3 pr-4 text-slate-700">{t.parcelCount}</td>
                    <td className="py-3 pr-4"><TruckStatusBadge status={t.status} /></td>
                    <td className="py-3">
                      <div className="flex justify-end gap-1">
                        <button
                          type="button"
                          onClick={() => setViewingTruck(t)}
                          className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                          aria-label={`View details for ${t.truckCode}`}
                        >
                          <Eye className="h-4 w-4" />
                        </button>
                        {canManageTrucks && (
                          <>
                            <button
                              type="button"
                              onClick={() => openEditForm(t)}
                              className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                              aria-label={`Edit ${t.truckCode}`}
                            >
                              <Pencil className="h-4 w-4" />
                            </button>
                            <button
                              type="button"
                              onClick={() => askDelete(t)}
                              className="rounded-md p-1.5 text-slate-500 hover:bg-red-50 hover:text-red-600"
                              aria-label={`Delete ${t.truckCode}`}
                            >
                              <Trash2 className="h-4 w-4" />
                            </button>
                          </>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {canManageTrucks && formOpen && (
        <TruckForm
          // key resets the form's state each time it opens for a different truck
          key={editingTruck?.id ?? "new"}
          truck={editingTruck}
          onSave={saveTruck}
          onCancel={closeForm}
        />
      )}

      {viewingTruck && (
        <TruckDetails
          key={viewingTruck.id}
          truck={viewingTruck}
          onClose={() => setViewingTruck(null)}
        />
      )}

      {canManageTrucks && deletingTruck && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !deleting && setDeletingTruck(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label="Confirm delete"
            className="relative w-full max-w-sm rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">Delete truck?</h2>
            <p className="mt-2 text-sm text-slate-500">
              {deletingTruck.truckCode} will be permanently removed.
            </p>
            {deleteError && (
              <p role="alert" className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700">
                {deleteError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setDeletingTruck(null)}
                disabled={deleting}
                className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                {deleteError ? "Close" : "Cancel"}
              </button>
              <button
                type="button"
                onClick={confirmDelete}
                disabled={deleting}
                className="rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700 disabled:cursor-not-allowed disabled:opacity-60"
              >
                {deleting ? "Deleting..." : "Delete"}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
