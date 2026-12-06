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
  Users,
  Link2,
  type LucideIcon,
} from "lucide-react";
import { createTruck, deleteTruck, getTrucks, updateTruck } from "@/lib/api/trucks";
import {
  activateDriver,
  assignDriverToTruck,
  createDriver,
  deactivateDriver,
  getAssignmentHistory,
  getDrivers,
  releaseDriverAssignment,
  setTruckAssignedDriver,
  updateDriver,
} from "@/lib/api/drivers";
import type {
  CreateDriverInput,
  DriverAssignmentHistoryItem,
  DriverSummary,
  UpdateDriverInput,
} from "@/lib/types/driver";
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
import DriverFormModal from "@/components/trucks/DriverFormModal";
import DriverDetailModal from "@/components/trucks/DriverDetailModal";
import {
  AssignmentsTabPanel,
  DriversTabPanel,
} from "@/components/trucks/DriversAndAssignmentsPanels";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

export default function TrucksPage() {
  const [activeTab, setActiveTab] = useState<"trucks" | "drivers" | "assignments">("trucks");

  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [drivers, setDrivers] = useState<DriverSummary[]>([]);
  const [driversLoading, setDriversLoading] = useState(true);
  const [driversError, setDriversError] = useState("");
  const [assignmentHistory, setAssignmentHistory] = useState<DriverAssignmentHistoryItem[]>([]);
  const [historyLoading, setHistoryLoading] = useState(true);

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

  const [driverFormOpen, setDriverFormOpen] = useState(false);
  const [editingDriver, setEditingDriver] = useState<DriverSummary | null>(null);
  const [viewingDriverId, setViewingDriverId] = useState<string | null>(null);

  // Fetches trucks, drivers, and assignment history from the backend API.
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

  async function loadDrivers() {
    try {
      setDrivers(await getDrivers());
      setDriversError("");
    } catch (error) {
      setDriversError(errorText(error, "Could not load drivers."));
    } finally {
      setDriversLoading(false);
    }
  }

  async function loadAssignmentHistory() {
    try {
      setAssignmentHistory(await getAssignmentHistory());
    } catch {
      // Non-fatal; history panel shows empty or stale state if unreachable
    } finally {
      setHistoryLoading(false);
    }
  }

  async function refreshAllFleetData() {
    await Promise.all([loadTrucks(), loadDrivers(), loadAssignmentHistory()]);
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

    getDrivers()
      .then((data) => {
        if (!cancelled) setDrivers(data);
      })
      .catch((error) => {
        if (!cancelled) setDriversError(errorText(error, "Could not load drivers."));
      })
      .finally(() => {
        if (!cancelled) setDriversLoading(false);
      });

    getAssignmentHistory()
      .then((data) => {
        if (!cancelled) setAssignmentHistory(data);
      })
      .catch(() => {})
      .finally(() => {
        if (!cancelled) setHistoryLoading(false);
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
    setEditingTruck(null);
    setFormOpen(true);
  }

  function openEditForm(truck: Truck) {
    setEditingTruck(truck);
    setFormOpen(true);
  }

  function closeForm() {
    setFormOpen(false);
    setEditingTruck(null);
  }

  // Called by the form. If this throws, the form stays open and shows the error.
  async function saveTruck(input: TruckInput, assignedDriverId: string | null) {
    if (editingTruck) {
      await updateTruck(editingTruck.id, input);
      const previousDriverId = editingTruck.assignedDriverId ?? null;
      if (assignedDriverId !== previousDriverId) {
        await setTruckAssignedDriver(editingTruck.id, assignedDriverId);
      }
      showSuccess(`Truck ${input.truckCode.toUpperCase()} updated.`);
    } else {
      const created = await createTruck(input);
      if (assignedDriverId) {
        await setTruckAssignedDriver(created.id, assignedDriverId);
      }
      showSuccess(`Truck ${input.truckCode.toUpperCase()} added.`);
    }
    closeForm();
    await refreshAllFleetData();
  }

  async function handleCreateDriver(input: CreateDriverInput) {
    const created = await createDriver(input);
    setDriverFormOpen(false);
    setEditingDriver(null);
    showSuccess(`Driver ${created.fullName} (${created.driverCode}) registered.`);
    await refreshAllFleetData();
  }

  async function handleUpdateDriver(id: string, input: UpdateDriverInput) {
    const updated = await updateDriver(id, input);
    setDriverFormOpen(false);
    setEditingDriver(null);
    showSuccess(`Driver ${updated.fullName} (${updated.driverCode}) updated.`);
    await refreshAllFleetData();
  }

  async function handleToggleDriverActive(driver: DriverSummary) {
    if (driver.isActive) {
      await deactivateDriver(driver.id);
      showSuccess(`Driver ${driver.driverCode} deactivated.`);
    } else {
      await activateDriver(driver.id);
      showSuccess(`Driver ${driver.driverCode} activated.`);
    }
    await refreshAllFleetData();
  }

  async function handleAssignDriver(driverId: string, truckId: string) {
    const created = await assignDriverToTruck(driverId, truckId);
    showSuccess(`Assigned ${created.driverName} to ${created.truckCode}.`);
    await refreshAllFleetData();
  }

  async function handleReleaseAssignment(assignmentId: string) {
    const released = await releaseDriverAssignment(assignmentId);
    showSuccess(`Released ${released.driverName} from ${released.truckCode}.`);
    await refreshAllFleetData();
  }

  function askDelete(truck: Truck) {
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
            View and manage fleet trucks, registered drivers, and 1-to-1 assignments.
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            onClick={() => {
              setEditingDriver(null);
              setDriverFormOpen(true);
            }}
            className="inline-flex items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
          >
            <Plus className="h-4 w-4" />
            Register Driver
          </button>
          <button
            type="button"
            onClick={openAddForm}
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
          >
            <Plus className="h-4 w-4" />
            Add Truck
          </button>
        </div>
      </section>

      <div className="flex flex-wrap gap-2 border-b border-slate-200 pb-2">
        <button
          type="button"
          onClick={() => setActiveTab("trucks")}
          className={`inline-flex items-center gap-2 rounded-lg px-3.5 py-2 text-sm font-medium transition ${
            activeTab === "trucks"
              ? "bg-blue-600 text-white"
              : "bg-white text-slate-700 hover:bg-slate-100"
          }`}
        >
          <TruckIcon className="h-4 w-4" />
          Trucks ({trucks.length})
        </button>
        <button
          type="button"
          onClick={() => setActiveTab("drivers")}
          className={`inline-flex items-center gap-2 rounded-lg px-3.5 py-2 text-sm font-medium transition ${
            activeTab === "drivers"
              ? "bg-blue-600 text-white"
              : "bg-white text-slate-700 hover:bg-slate-100"
          }`}
        >
          <Users className="h-4 w-4" />
          Drivers ({drivers.length})
        </button>
        <button
          type="button"
          onClick={() => setActiveTab("assignments")}
          className={`inline-flex items-center gap-2 rounded-lg px-3.5 py-2 text-sm font-medium transition ${
            activeTab === "assignments"
              ? "bg-blue-600 text-white"
              : "bg-white text-slate-700 hover:bg-slate-100"
          }`}
        >
          <Link2 className="h-4 w-4" />
          Assignments ({assignmentHistory.filter((a) => a.isActive).length} active)
        </button>
      </div>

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

      {activeTab === "drivers" ? (
        <DriversTabPanel
          drivers={drivers}
          loading={driversLoading}
          error={driversError}
          onRetry={() => {
            setDriversLoading(true);
            loadDrivers();
          }}
          onOpenRegister={() => {
            setEditingDriver(null);
            setDriverFormOpen(true);
          }}
          onOpenEdit={(d) => {
            setEditingDriver(d);
            setDriverFormOpen(true);
          }}
          onOpenProfile={(driverId) => setViewingDriverId(driverId)}
          onToggleActive={handleToggleDriverActive}
          onReleaseAssignment={handleReleaseAssignment}
        />
      ) : activeTab === "assignments" ? (
        <AssignmentsTabPanel
          trucks={trucks}
          drivers={drivers}
          history={assignmentHistory}
          loading={historyLoading}
          onAssign={handleAssignDriver}
          onRelease={handleReleaseAssignment}
        />
      ) : (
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
            <p className="mt-1 text-sm text-slate-500">Add your first truck to get started.</p>
            <button
              type="button"
              onClick={openAddForm}
              className="mt-4 inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
            >
              <Plus className="h-4 w-4" />
              Add Truck
            </button>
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
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
      )}

      {formOpen && (
        <TruckForm
          // key resets the form's state each time it opens for a different truck
          key={editingTruck?.id ?? "new"}
          truck={editingTruck}
          drivers={drivers}
          onSave={saveTruck}
          onCancel={closeForm}
        />
      )}

      {driverFormOpen && (
        <DriverFormModal
          key={editingDriver?.id ?? "new-driver"}
          driver={editingDriver}
          onCreate={handleCreateDriver}
          onUpdate={handleUpdateDriver}
          onCancel={() => {
            setDriverFormOpen(false);
            setEditingDriver(null);
          }}
        />
      )}

      {viewingDriverId && (
        <DriverDetailModal
          key={viewingDriverId}
          driverId={viewingDriverId}
          onClose={() => setViewingDriverId(null)}
          onReleaseAssignment={handleReleaseAssignment}
        />
      )}

      {viewingTruck && (
        <TruckDetails
          key={viewingTruck.id}
          truck={viewingTruck}
          onClose={() => setViewingTruck(null)}
        />
      )}

      {deletingTruck && (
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
