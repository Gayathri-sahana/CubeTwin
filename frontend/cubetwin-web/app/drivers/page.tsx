"use client";

import { useEffect, useRef, useState } from "react";
import {
  CheckCircle2,
  CircleCheck,
  Eye,
  Link2,
  Plus,
  UserCheck,
  UserX,
  Users,
  type LucideIcon,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import {
  activateDriver,
  assignDriverToTruck,
  createDriver,
  deactivateDriver,
  getAssignmentHistory,
  getDrivers,
  releaseDriverAssignment,
  updateDriver,
} from "@/lib/api/drivers";
import { getTrucks } from "@/lib/api/trucks";
import type {
  CreateDriverInput,
  DriverAssignmentHistoryItem,
  DriverSummary,
  UpdateDriverInput,
} from "@/lib/types/driver";
import type { Truck } from "@/lib/types/truck";
import DriverFormModal from "@/components/trucks/DriverFormModal";
import DriverDetailModal from "@/components/trucks/DriverDetailModal";
import {
  AssignmentsTabPanel,
  DriversTabPanel,
} from "@/components/trucks/DriversAndAssignmentsPanels";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

export default function DriversPage() {
  const { user } = useAuth();
  const canManageDrivers = isSupervisorOrAdmin(user);

  const [activeTab, setActiveTab] = useState<"drivers" | "assignments">("drivers");

  const [drivers, setDrivers] = useState<DriverSummary[]>([]);
  const [driversLoading, setDriversLoading] = useState(true);
  const [driversError, setDriversError] = useState("");
  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [assignmentHistory, setAssignmentHistory] = useState<DriverAssignmentHistoryItem[]>([]);
  const [historyLoading, setHistoryLoading] = useState(true);

  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const [driverFormOpen, setDriverFormOpen] = useState(false);
  const [editingDriver, setEditingDriver] = useState<DriverSummary | null>(null);
  const [viewingDriverId, setViewingDriverId] = useState<string | null>(null);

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

  async function loadTrucks() {
    try {
      setTrucks(await getTrucks());
    } catch {
      // Non-fatal; truck choices for assignment will be empty or stale if unreachable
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

  async function refreshAll() {
    await Promise.all([loadDrivers(), loadTrucks(), loadAssignmentHistory()]);
  }

  // Load driver, truck and assignment data when the page opens.
  useEffect(() => {
    let cancelled = false;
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

    getTrucks()
      .then((data) => {
        if (!cancelled) setTrucks(data);
      })
      .catch(() => {});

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

  function showSuccess(message: string) {
    setSuccessMessage(message);
    if (successTimer.current) clearTimeout(successTimer.current);
    successTimer.current = setTimeout(() => setSuccessMessage(""), 5000);
  }

  async function handleCreateDriver(input: CreateDriverInput) {
    const created = await createDriver(input);
    setDriverFormOpen(false);
    setEditingDriver(null);
    showSuccess(`Driver ${created.fullName} (${created.driverCode}) registered.`);
    await refreshAll();
  }

  async function handleUpdateDriver(id: string, input: UpdateDriverInput) {
    const updated = await updateDriver(id, input);
    setDriverFormOpen(false);
    setEditingDriver(null);
    showSuccess(`Driver ${updated.fullName} (${updated.driverCode}) updated.`);
    await refreshAll();
  }

  async function handleToggleDriverActive(driver: DriverSummary) {
    if (driver.isActive) {
      await deactivateDriver(driver.id);
      showSuccess(`Driver ${driver.driverCode} deactivated.`);
    } else {
      await activateDriver(driver.id);
      showSuccess(`Driver ${driver.driverCode} activated.`);
    }
    await refreshAll();
  }

  async function handleAssignDriver(driverId: string, truckId: string) {
    const created = await assignDriverToTruck(driverId, truckId);
    showSuccess(`Assigned ${created.driverName} to ${created.truckCode}.`);
    await refreshAll();
  }

  async function handleReleaseAssignment(assignmentId: string) {
    const released = await releaseDriverAssignment(assignmentId);
    showSuccess(`Released ${released.driverName} from ${released.truckCode}.`);
    await refreshAll();
  }

  function openRegister() {
    if (!canManageDrivers) return;
    setEditingDriver(null);
    setDriverFormOpen(true);
  }

  const summaryCards: { title: string; value: number; icon: LucideIcon }[] = [
    { title: "Total Drivers", value: drivers.length, icon: Users },
    {
      title: "Available Drivers",
      value: drivers.filter((d) => d.availabilityStatus === "Available").length,
      icon: CircleCheck,
    },
    {
      title: "Assigned Drivers",
      value: drivers.filter((d) => d.availabilityStatus === "Assigned").length,
      icon: UserCheck,
    },
    {
      title: "Inactive Drivers",
      value: drivers.filter((d) => d.availabilityStatus === "Inactive").length,
      icon: UserX,
    },
  ];

  const tabClass = (active: boolean) =>
    `inline-flex items-center gap-2 rounded-lg px-3.5 py-2 text-sm font-medium transition ${
      active ? "bg-blue-600 text-white" : "bg-white text-slate-700 hover:bg-slate-100"
    }`;

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">Driver Management</h1>
          <p className="mt-1 text-sm text-slate-500">
            Manage driver profiles, licence details, availability and 1-to-1 truck assignments.
          </p>
        </div>
        {canManageDrivers ? (
          <button
            type="button"
            onClick={openRegister}
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
          >
            <Plus className="h-4 w-4" />
            Register Driver
          </button>
        ) : (
          <span
            className="inline-flex items-center gap-1.5 rounded-full border border-slate-200 bg-slate-100 px-3 py-1.5 text-xs font-medium text-slate-600"
            title="Supervisors and Administrators can register, edit, or assign drivers."
          >
            <Eye className="h-3.5 w-3.5 text-slate-500" />
            View only
          </span>
        )}
      </section>

      <div className="flex flex-wrap gap-2 border-b border-slate-200 pb-2">
        <button type="button" onClick={() => setActiveTab("drivers")} className={tabClass(activeTab === "drivers")}>
          <Users className="h-4 w-4" />
          Drivers ({drivers.length})
        </button>
        <button type="button" onClick={() => setActiveTab("assignments")} className={tabClass(activeTab === "assignments")}>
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
              {driversLoading || driversError ? "–" : value}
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
          canManage={canManageDrivers}
          onRetry={() => {
            setDriversLoading(true);
            loadDrivers();
          }}
          onOpenRegister={openRegister}
          onOpenEdit={(d) => {
            if (!canManageDrivers) return;
            setEditingDriver(d);
            setDriverFormOpen(true);
          }}
          onOpenProfile={(driverId) => setViewingDriverId(driverId)}
          onToggleActive={handleToggleDriverActive}
          onReleaseAssignment={handleReleaseAssignment}
        />
      ) : (
        <AssignmentsTabPanel
          trucks={trucks}
          drivers={drivers}
          history={assignmentHistory}
          loading={historyLoading}
          canManage={canManageDrivers}
          onAssign={handleAssignDriver}
          onRelease={handleReleaseAssignment}
        />
      )}

      {canManageDrivers && driverFormOpen && (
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
          canManage={canManageDrivers}
          onClose={() => setViewingDriverId(null)}
          onReleaseAssignment={handleReleaseAssignment}
        />
      )}
    </div>
  );
}
