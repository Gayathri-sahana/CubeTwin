"use client";

import { useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  CheckCircle2,
  Loader2,
  Pencil,
  Plus,
  Search,
  Trash2,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import {
  createParcel,
  deleteParcel,
  getParcels,
  updateParcel,
} from "@/lib/api/parcels";
import { type ParcelSaveWorkflowResult } from "@/lib/utils/parcel-route-workflow";
import { parcelStatuses, type Parcel, type ParcelInput, type ParcelStatus } from "@/lib/types/parcel";
import { formatDimensionsM } from "@/lib/utils/units";
import StatusBadge from "@/components/parcels/StatusBadge";
import ParcelForm from "@/components/parcels/ParcelForm";
import ParcelDetails from "@/components/parcels/ParcelDetails";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function getParcelDeleteBlockReason(parcel: Parcel): string | null {
  if (parcel.status === "Delivered") {
    return "Delivered parcels cannot be deleted and are retained permanently for delivery history.";
  }
  if (parcel.status !== "Received") {
    return `Parcels with status ${parcel.status} cannot be deleted. Only unassigned Received parcels can be deleted.`;
  }
  if (parcel.routeStopId || parcel.routeId) {
    const routeLabel = parcel.routeCode ? `route ${parcel.routeCode}` : "a route stop";
    return `Assigned to ${routeLabel} — cannot delete while assigned to a route stop.`;
  }
  return null;
}

export default function ParcelsPage() {
  const { user } = useAuth();
  const canDeleteParcels = isSupervisorOrAdmin(user);

  const [parcels, setParcels] = useState<Parcel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<ParcelStatus | "All">("All");

  const [formOpen, setFormOpen] = useState(false);
  const [editingParcel, setEditingParcel] = useState<Parcel | null>(null);
  const [viewingParcel, setViewingParcel] = useState<Parcel | null>(null);
  const [deletingParcel, setDeletingParcel] = useState<Parcel | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState("");

  // Fetches parcels from the backend API.
  async function loadParcels() {
    try {
      setParcels(await getParcels());
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load parcels."));
    } finally {
      setLoading(false);
    }
  }

  // Load parcels when the page opens.
  useEffect(() => {
    let cancelled = false;
    getParcels()
      .then((data) => {
        if (!cancelled) setParcels(data);
      })
      .catch((error) => {
        if (!cancelled) setLoadError(errorText(error, "Could not load parcels."));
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
    loadParcels();
  }

  function showSuccess(message: string) {
    setSuccessMessage(message);
    if (successTimer.current) clearTimeout(successTimer.current);
    successTimer.current = setTimeout(() => setSuccessMessage(""), 5000);
  }

  const query = search.trim().toLowerCase();
  const visibleParcels = parcels.filter((p) => {
    const matchesSearch =
      query === "" ||
      p.trackingNumber.toLowerCase().includes(query) ||
      p.destination.toLowerCase().includes(query) ||
      (p.truckId ?? "").toLowerCase().includes(query) ||
      (p.routeCode ?? "").toLowerCase().includes(query);
    const matchesStatus = statusFilter === "All" || p.status === statusFilter;
    return matchesSearch && matchesStatus;
  });

  function openAddForm() {
    setEditingParcel(null);
    setFormOpen(true);
  }

  function openEditForm(parcel: Parcel) {
    setEditingParcel(parcel);
    setFormOpen(true);
  }

  function closeForm() {
    setFormOpen(false);
    setEditingParcel(null);
  }

  // Called by the form. Atomic backend persistence for parcel + routeStopParcel via POST/PUT /api/parcels.
  async function saveParcel(
    input: ParcelInput,
  ): Promise<ParcelSaveWorkflowResult | void> {
    if (editingParcel) {
      await updateParcel(editingParcel.id, input);
      showSuccess(`Parcel ${input.trackingNumber} updated.`);
      closeForm();
      await loadParcels();
      return { status: "completed", parcel: editingParcel, routeAssigned: Boolean(input.routeId) };
    }

    const created = await createParcel(input);
    showSuccess(
      created.routeCode
        ? `Parcel ${created.trackingNumber} added and assigned to ${created.routeCode}.`
        : `Parcel ${created.trackingNumber} added.`,
    );
    closeForm();
    await loadParcels();
    return { status: "completed", parcel: created, routeAssigned: Boolean(created.routeId) };
  }

  async function handleRecoveryResolved() {
    closeForm();
    await loadParcels();
    showSuccess("Parcel list updated.");
  }

  function askDelete(parcel: Parcel) {
    if (!canDeleteParcels || getParcelDeleteBlockReason(parcel)) return;
    setDeleteError("");
    setDeletingParcel(parcel);
  }

  async function confirmDelete() {
    if (!deletingParcel || deleting || deleteError) return;
    setDeleting(true);
    setDeleteError("");
    try {
      await deleteParcel(deletingParcel.id);
      showSuccess(`Parcel ${deletingParcel.trackingNumber} deleted.`);
      setDeletingParcel(null);
      await loadParcels();
    } catch (error) {
      setDeleteError(errorText(error, "Could not delete the parcel."));
    } finally {
      setDeleting(false);
    }
  }

  const countText = loading
    ? "Loading..."
    : visibleParcels.length === parcels.length
      ? `${parcels.length} parcels`
      : `${visibleParcels.length} of ${parcels.length} parcels`;

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            Parcel Management
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            View, search, and manage parcel records.
          </p>
        </div>
        <button
          type="button"
          onClick={openAddForm}
          className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
        >
          <Plus className="h-4 w-4" />
          Add Parcel
        </button>
      </section>

      {successMessage && (
        <div
          role="status"
          className="flex items-center gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800"
        >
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
              placeholder="Search by tracking number, destination, or truck"
              aria-label="Search parcels"
              className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value as ParcelStatus | "All")}
            aria-label="Filter by status"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
          >
            <option value="All">All statuses</option>
            {parcelStatuses.map((s) => (
              <option key={s} value={s}>{s}</option>
            ))}
          </select>
          <p className="shrink-0 text-sm text-slate-500">{countText}</p>
        </div>

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading parcels...
          </div>
        ) : loadError ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">
              Could not load parcels
            </p>
            <p className="mt-1 max-w-md text-sm text-red-700">{loadError}</p>
            <button
              type="button"
              onClick={retryLoad}
              className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
            >
              Try again
            </button>
          </div>
        ) : parcels.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No parcels yet</p>
            <p className="mt-1 text-sm text-slate-500">
              Add your first parcel to get started.
            </p>
            <button
              type="button"
              onClick={openAddForm}
              className="mt-4 inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
            >
              <Plus className="h-4 w-4" />
              Add Parcel
            </button>
          </div>
        ) : visibleParcels.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No parcels found</p>
            <p className="mt-1 text-sm text-slate-500">
              Try a different search term or status filter.
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[800px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Tracking Number</th>
                  <th className="py-2 pr-4 font-medium">Truck</th>
                  <th className="py-2 pr-4 font-medium">Route ID</th>
                  <th className="py-2 pr-4 font-medium">Destination</th>
                  <th className="py-2 pr-4 font-medium">Stop Sequence</th>
                  <th className="py-2 pr-4 font-medium">Dimensions</th>
                  <th className="py-2 pr-4 font-medium">Weight</th>
                  <th className="py-2 pr-4 font-medium">Status</th>
                  <th className="py-2 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {visibleParcels.map((p) => (
                  <tr key={p.id} className="hover:bg-slate-50">
                    <td className="py-3 pr-4">
                      <button
                        type="button"
                        onClick={() => setViewingParcel(p)}
                        className="font-medium text-blue-600 hover:underline"
                      >
                        {p.trackingNumber}
                      </button>
                      {p.fragile && (
                        <span className="ml-2 rounded bg-amber-50 px-1.5 py-0.5 text-xs text-amber-700">
                          Fragile
                        </span>
                      )}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.truckId ?? <span className="text-slate-400">Unassigned</span>}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.routeCode ? (
                        <span className="inline-flex items-center gap-1 rounded bg-indigo-50 px-2 py-0.5 text-xs font-medium text-indigo-700">
                          {p.routeCode}
                        </span>
                      ) : (
                        <span className="text-slate-400">Unassigned</span>
                      )}
                    </td>
                    <td className="py-3 pr-4 text-slate-700">
                      {p.routeId ? (
                        p.destination
                      ) : (
                        <span className="text-slate-400">—</span>
                      )}
                    </td>
                    <td className="py-3 pr-4 text-slate-700">
                      {p.routeStopSequence ? (
                        `#${p.routeStopSequence}${p.routeStopName ? ` · ${p.routeStopName}` : ""}`
                      ) : (
                        <span className="text-slate-400">—</span>
                      )}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {formatDimensionsM(p.lengthM, p.widthM, p.heightM)}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">{p.weightKg} kg</td>
                    <td className="py-3 pr-4"><StatusBadge status={p.status} /></td>
                    <td className="py-3">
                      <div className="flex justify-end gap-1">
                        <button
                          type="button"
                          onClick={() => openEditForm(p)}
                          className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                          aria-label={`Edit ${p.trackingNumber}`}
                        >
                          <Pencil className="h-4 w-4" />
                        </button>
                        {canDeleteParcels && (() => {
                          const deleteBlockReason = getParcelDeleteBlockReason(p);
                          return (
                            <button
                              type="button"
                              onClick={() => askDelete(p)}
                              disabled={Boolean(deleteBlockReason)}
                              title={deleteBlockReason ?? `Delete ${p.trackingNumber}`}
                              className="rounded-md p-1.5 text-slate-500 hover:bg-red-50 hover:text-red-600 disabled:cursor-not-allowed disabled:opacity-40"
                              aria-label={`Delete ${p.trackingNumber}`}
                            >
                              <Trash2 className="h-4 w-4" />
                            </button>
                          );
                        })()}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {formOpen && (
        <ParcelForm
          // key resets the form's state each time it opens for a different parcel
          key={editingParcel?.id ?? "new"}
          parcel={editingParcel}
          existingParcels={parcels}
          onSave={saveParcel}
          onRecoveryResolved={handleRecoveryResolved}
          onCancel={closeForm}
        />
      )}

      {viewingParcel && (
        <ParcelDetails parcel={viewingParcel} onClose={() => setViewingParcel(null)} />
      )}

      {canDeleteParcels && deletingParcel && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !deleting && setDeletingParcel(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label="Confirm delete"
            className="relative w-full max-w-sm rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">Delete parcel?</h2>
            <p className="mt-2 text-sm text-slate-500">
              {deletingParcel.trackingNumber} will be permanently removed.
            </p>
            {deleteError && (
              <p role="alert" className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700">
                {deleteError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => {
                  setDeletingParcel(null);
                  setDeleteError("");
                }}
                disabled={deleting}
                className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                {deleteError ? "Close" : "Cancel"}
              </button>
              {!deleteError && (
                <button
                  type="button"
                  onClick={confirmDelete}
                  disabled={deleting}
                  className="rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700 disabled:cursor-not-allowed disabled:opacity-60"
                >
                  {deleting ? "Deleting..." : "Delete"}
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
