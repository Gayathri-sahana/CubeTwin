"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  CalendarClock,
  CheckCircle2,
  CircleCheck,
  Eye,
  Loader2,
  Pencil,
  Plus,
  RefreshCw,
  Route as RouteIcon,
  Search,
  Trash2,
  Truck as TruckIcon,
  type LucideIcon,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import {
  createRoute,
  deleteRoute,
  getRoutes,
  updateRoute,
} from "@/lib/api/routes";
import {
  isActiveRouteStatus,
  routeStatuses,
  routeStatusLabels,
  type RouteStatus,
  type RouteSummary,
  type UpdateRouteInput,
} from "@/lib/types/route";
import { RouteStatusBadge } from "@/components/routes/RouteStatusBadge";
import RouteForm from "@/components/routes/RouteForm";
import RouteDetails from "@/components/routes/RouteDetails";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function kg(value: number) {
  return `${value.toLocaleString()} kg`;
}

function formatDate(iso: string) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleDateString(undefined, { dateStyle: "medium" });
}

export default function RoutesPage() {
  const { user } = useAuth();
  const canManageRoutes = isSupervisorOrAdmin(user);

  const [routes, setRoutes] = useState<RouteSummary[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [loadError, setLoadError] = useState("");
  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<RouteStatus | "All">("All");

  const [formOpen, setFormOpen] = useState(false);
  const [editingRoute, setEditingRoute] = useState<RouteSummary | null>(null);
  const [viewingRouteId, setViewingRouteId] = useState<string | null>(null);
  const [detailRefreshKey, setDetailRefreshKey] = useState(0);

  const [deletingRoute, setDeletingRoute] = useState<RouteSummary | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState("");

  useEffect(() => {
    return () => {
      if (successTimer.current) clearTimeout(successTimer.current);
    };
  }, []);

  const loadRoutes = useCallback(async () => {
    try {
      setRoutes(await getRoutes());
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load routes."));
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    getRoutes()
      .then((data) => {
        if (!cancelled) setRoutes(data);
      })
      .catch((error) => {
        if (!cancelled) setLoadError(errorText(error, "Could not load routes."));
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
    loadRoutes();
  }

  function handleRefresh() {
    if (refreshing || loading) return;
    setRefreshing(true);
    loadRoutes();
  }

  function showSuccess(message: string) {
    setSuccessMessage(message);
    if (successTimer.current) clearTimeout(successTimer.current);
    successTimer.current = setTimeout(() => setSuccessMessage(""), 5000);
  }

  const query = search.trim().toLowerCase();
  const visibleRoutes = routes.filter((r) => {
    const matchesSearch =
      query === "" ||
      r.routeCode.toLowerCase().includes(query) ||
      r.routeName.toLowerCase().includes(query) ||
      r.truck.truckCode.toLowerCase().includes(query) ||
      r.truck.registrationNumber.toLowerCase().includes(query);
    const matchesStatus = statusFilter === "All" || r.status === statusFilter;
    return matchesSearch && matchesStatus;
  });
  const filtersActive = query !== "" || statusFilter !== "All";

  function clearFilters() {
    setSearch("");
    setStatusFilter("All");
  }

  function openCreateForm() {
    setEditingRoute(null);
    setFormOpen(true);
  }

  function openEditForm(route: RouteSummary) {
    setEditingRoute(route);
    setFormOpen(true);
  }

  function closeForm() {
    setFormOpen(false);
    setEditingRoute(null);
  }

  async function saveRoute(input: UpdateRouteInput) {
    if (editingRoute) {
      await updateRoute(editingRoute.id, input);
      showSuccess(`Route ${input.routeCode.toUpperCase()} updated.`);
      if (viewingRouteId === editingRoute.id) {
        setDetailRefreshKey((k) => k + 1);
      }
    } else {
      await createRoute(input);
      showSuccess(`Route ${input.routeCode.toUpperCase()} created.`);
    }
    closeForm();
    await loadRoutes();
  }

  function askDelete(route: RouteSummary) {
    setDeleteError("");
    setDeletingRoute(route);
  }

  async function confirmDelete() {
    if (!deletingRoute || deleting) return;
    setDeleting(true);
    setDeleteError("");
    try {
      await deleteRoute(deletingRoute.id);
      showSuccess(`Route ${deletingRoute.routeCode} deleted.`);
      if (viewingRouteId === deletingRoute.id) {
        setViewingRouteId(null);
      }
      setDeletingRoute(null);
      await loadRoutes();
    } catch (error) {
      setDeleteError(errorText(error, "Could not delete the route."));
    } finally {
      setDeleting(false);
    }
  }

  const summaryCards: { title: string; value: number; icon: LucideIcon }[] = [
    { title: "Total Routes", value: routes.length, icon: RouteIcon },
    {
      title: "Planned Routes",
      value: routes.filter((r) => r.status === "Planned").length,
      icon: CalendarClock,
    },
    {
      title: "In Progress Routes",
      value: routes.filter((r) => r.status === "InProgress").length,
      icon: TruckIcon,
    },
    {
      title: "Completed Routes",
      value: routes.filter((r) => r.status === "Completed").length,
      icon: CircleCheck,
    },
  ];

  const countText = loading
    ? "Loading..."
    : visibleRoutes.length === routes.length
      ? `${routes.length} ${routes.length === 1 ? "route" : "routes"}`
      : `${visibleRoutes.length} of ${routes.length} routes`;

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            Fleet & Routes
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Plan delivery routes, manage ordered stops, and assign parcels to
            trucks.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleRefresh}
            disabled={loading || refreshing}
            className="inline-flex items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
            aria-label="Refresh routes"
          >
            <RefreshCw
              className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
            />
            Refresh
          </button>
          {canManageRoutes && (
            <button
              type="button"
              onClick={openCreateForm}
              className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
            >
              <Plus className="h-4 w-4" />
              Create Route
            </button>
          )}
        </div>
      </section>

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {summaryCards.map(({ title, value, icon: Icon }) => (
          <div
            key={title}
            className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"
          >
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
              placeholder="Search by route code, route name, or assigned truck"
              aria-label="Search routes"
              className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            />
          </div>
          <select
            value={statusFilter}
            onChange={(e) =>
              setStatusFilter(e.target.value as RouteStatus | "All")
            }
            aria-label="Filter by status"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
          >
            <option value="All">All statuses</option>
            {routeStatuses.map((s) => (
              <option key={s} value={s}>
                {routeStatusLabels[s]}
              </option>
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
            Loading routes...
          </div>
        ) : loadError ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">
              Could not load routes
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
        ) : routes.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">No routes yet</p>
            <p className="mt-1 text-sm text-slate-500">
              {canManageRoutes
                ? "Create your first delivery route to start adding stops and assigning parcels."
                : "No delivery routes have been created yet."}
            </p>
            {canManageRoutes && (
              <button
                type="button"
                onClick={openCreateForm}
                className="mt-4 inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
              >
                <Plus className="h-4 w-4" />
                Create Route
              </button>
            )}
          </div>
        ) : visibleRoutes.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">
              No routes found
            </p>
            <p className="mt-1 text-sm text-slate-500">
              Try a different search term or status filter.
            </p>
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
            <table className="w-full min-w-[1060px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Route Code</th>
                  <th className="py-2 pr-4 font-medium">Route Name</th>
                  <th className="py-2 pr-4 font-medium">Assigned Truck</th>
                  <th className="py-2 pr-4 font-medium">Status</th>
                  <th className="py-2 pr-4 font-medium">Stops</th>
                  <th className="py-2 pr-4 font-medium">Parcels</th>
                  <th className="py-2 pr-4 font-medium">Assigned Weight</th>
                  <th className="py-2 pr-4 font-medium">Remaining</th>
                  <th className="py-2 pr-4 font-medium">Created</th>
                  <th className="py-2 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {visibleRoutes.map((r) => {
                  const canEdit = isActiveRouteStatus(r.status);
                  const canDelete = r.status === "Planned";
                  return (
                    <tr key={r.id} className="hover:bg-slate-50">
                      <td className="whitespace-nowrap py-3 pr-4">
                        <button
                          type="button"
                          onClick={() => setViewingRouteId(r.id)}
                          className="font-medium text-blue-600 hover:underline"
                        >
                          {r.routeCode}
                        </button>
                      </td>
                      <td className="py-3 pr-4 font-medium text-slate-900">
                        {r.routeName}
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                        <span className="font-medium text-slate-900">
                          {r.truck.truckCode}
                        </span>
                        <span className="ml-1.5 text-xs text-slate-500">
                          ({r.truck.registrationNumber})
                        </span>
                      </td>
                      <td className="py-3 pr-4">
                        <RouteStatusBadge status={r.status} />
                      </td>
                      <td className="py-3 pr-4 text-slate-700">
                        {r.stopCount}
                      </td>
                      <td className="py-3 pr-4 text-slate-700">
                        {r.parcelCount}
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                        {kg(r.assignedWeight)}
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                        {kg(r.remainingWeight)}
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-500">
                        {formatDate(r.createdAt)}
                      </td>
                      <td className="py-3">
                        <div className="flex justify-end gap-1">
                          <button
                            type="button"
                            onClick={() => setViewingRouteId(r.id)}
                            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                            aria-label={`View details for ${r.routeCode}`}
                          >
                            <Eye className="h-4 w-4" />
                          </button>
                          {canManageRoutes && (
                            <>
                              <button
                                type="button"
                                onClick={() => openEditForm(r)}
                                disabled={!canEdit}
                                title={
                                  canEdit
                                    ? `Edit ${r.routeCode}`
                                    : `Closed routes (${routeStatusLabels[r.status]}) cannot be edited`
                                }
                                className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900 disabled:cursor-not-allowed disabled:opacity-40"
                                aria-label={`Edit ${r.routeCode}`}
                              >
                                <Pencil className="h-4 w-4" />
                              </button>
                              <button
                                type="button"
                                onClick={() => askDelete(r)}
                                disabled={!canDelete}
                                title={
                                  canDelete
                                    ? `Delete ${r.routeCode}`
                                    : "Only Planned routes can be deleted. Active, Completed, and Cancelled routes are retained for operational history."
                                }
                                className="rounded-md p-1.5 text-slate-500 hover:bg-red-50 hover:text-red-600 disabled:cursor-not-allowed disabled:opacity-40"
                                aria-label={`Delete ${r.routeCode}`}
                              >
                                <Trash2 className="h-4 w-4" />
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

      {viewingRouteId && (
        <RouteDetails
          key={`route-details-${viewingRouteId}`}
          routeId={viewingRouteId}
          refreshKey={detailRefreshKey}
          canManage={canManageRoutes}
          onClose={() => setViewingRouteId(null)}
          onEditRoute={openEditForm}
          onRouteChanged={loadRoutes}
        />
      )}

      {canManageRoutes && formOpen && (
        <RouteForm
          key={`route-form-${editingRoute?.id ?? "new"}`}
          route={editingRoute}
          onSave={saveRoute}
          onCancel={closeForm}
        />
      )}

      {canManageRoutes && deletingRoute && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => !deleting && setDeletingRoute(null)}
            aria-hidden="true"
          />
          <div
            role="alertdialog"
            aria-modal="true"
            aria-label="Confirm delete route"
            className="relative w-full max-w-sm rounded-xl bg-white p-5 shadow-xl"
          >
            <h2 className="text-base font-semibold text-slate-900">
              Delete route?
            </h2>
            <p className="mt-2 text-sm text-slate-500">
              {deletingRoute.routeCode} ({deletingRoute.routeName}) will be
              permanently removed.
            </p>
            {deleteError && (
              <p
                role="alert"
                className="mt-3 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
              >
                {deleteError}
              </p>
            )}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setDeletingRoute(null)}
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
