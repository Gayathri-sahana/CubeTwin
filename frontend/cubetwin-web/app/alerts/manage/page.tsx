"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import {
  AlertCircle,
  ArrowLeft,
  Bell,
  ChevronLeft,
  ChevronRight,
  Eye,
  Loader2,
  RefreshCw,
  Search,
} from "lucide-react";
import { getAlerts } from "@/lib/api/alerts";
import {
  alertCategories,
  alertSeverities,
  alertStatuses,
  alertStatusLabels,
  userRoleLabels,
  type AlertCategory,
  type AlertSeverity,
  type AlertStatus,
  type AlertSummaryItem,
} from "@/lib/types/alert";
import {
  AlertSeverityBadge,
  AlertStatusBadge,
} from "@/components/alerts/AlertBadges";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function formatDateTime(iso: string) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
}

const PAGE_SIZE = 10;

export default function AlertManagementPage() {
  const [alerts, setAlerts] = useState<AlertSummaryItem[]>([]);
  const [page, setPage] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(0);

  const [searchInput, setSearchInput] = useState("");
  const [searchQuery, setSearchQuery] = useState("");
  const [categoryFilter, setCategoryFilter] = useState<AlertCategory | "All">(
    "All",
  );
  const [severityFilter, setSeverityFilter] = useState<AlertSeverity | "All">(
    "All",
  );
  const [statusFilter, setStatusFilter] = useState<AlertStatus | "All">("All");

  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [loadError, setLoadError] = useState("");

  // Debounce search input slightly to avoid firing a request on every keystroke.
  useEffect(() => {
    const timer = setTimeout(() => {
      setSearchQuery(searchInput.trim());
      setPage(1);
    }, 250);
    return () => clearTimeout(timer);
  }, [searchInput]);

  const fetchAlerts = useCallback(async () => {
    try {
      const data = await getAlerts({
        category: categoryFilter === "All" ? undefined : categoryFilter,
        severity: severityFilter === "All" ? undefined : severityFilter,
        status: statusFilter === "All" ? undefined : statusFilter,
        search: searchQuery || undefined,
        page,
        pageSize: PAGE_SIZE,
      });
      setAlerts(data.items);
      setTotalCount(data.totalCount);
      setTotalPages(data.totalPages);
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load alerts."));
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [categoryFilter, severityFilter, statusFilter, searchQuery, page]);

  useEffect(() => {
    let cancelled = false;
    getAlerts({
      category: categoryFilter === "All" ? undefined : categoryFilter,
      severity: severityFilter === "All" ? undefined : severityFilter,
      status: statusFilter === "All" ? undefined : statusFilter,
      search: searchQuery || undefined,
      page,
      pageSize: PAGE_SIZE,
    })
      .then((data) => {
        if (!cancelled) {
          setAlerts(data.items);
          setTotalCount(data.totalCount);
          setTotalPages(data.totalPages);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(errorText(error, "Could not load alerts."));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [categoryFilter, severityFilter, statusFilter, searchQuery, page]);

  const filtersActive =
    searchInput.trim() !== "" ||
    categoryFilter !== "All" ||
    severityFilter !== "All" ||
    statusFilter !== "All";

  function clearFilters() {
    setSearchInput("");
    setSearchQuery("");
    setCategoryFilter("All");
    setSeverityFilter("All");
    setStatusFilter("All");
    setPage(1);
  }

  function handleRefresh() {
    if (loading || refreshing) return;
    setRefreshing(true);
    fetchAlerts();
  }

  function retryLoad() {
    setLoading(true);
    fetchAlerts();
  }

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <Link
            href="/alerts"
            className="mb-1.5 inline-flex items-center gap-1.5 text-xs font-medium text-blue-600 hover:underline"
          >
            <ArrowLeft className="h-3.5 w-3.5" />
            Back to Alerts Dashboard
          </Link>
          <h1 className="text-xl font-semibold text-slate-900">
            Alert Management
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Search, filter, inspect, and manage operational alerts across
            CubeTwin.
          </p>
        </div>
        <button
          type="button"
          onClick={handleRefresh}
          disabled={loading || refreshing}
          className="inline-flex items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          aria-label="Refresh alerts"
        >
          <RefreshCw
            className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
          />
          Refresh
        </button>
      </section>

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex flex-col gap-3 lg:flex-row lg:items-center">
          <div className="relative flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
            <input
              type="search"
              value={searchInput}
              onChange={(e) => setSearchInput(e.target.value)}
              placeholder="Search by alert code or title"
              aria-label="Search alerts"
              className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            />
          </div>
          <div className="flex flex-wrap items-center gap-2">
            <select
              value={categoryFilter}
              onChange={(e) => {
                setCategoryFilter(e.target.value as AlertCategory | "All");
                setPage(1);
              }}
              aria-label="Filter by category"
              className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            >
              <option value="All">All categories</option>
              {alertCategories.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>

            <select
              value={severityFilter}
              onChange={(e) => {
                setSeverityFilter(e.target.value as AlertSeverity | "All");
                setPage(1);
              }}
              aria-label="Filter by severity"
              className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            >
              <option value="All">All severities</option>
              {alertSeverities.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>

            <select
              value={statusFilter}
              onChange={(e) => {
                setStatusFilter(e.target.value as AlertStatus | "All");
                setPage(1);
              }}
              aria-label="Filter by status"
              className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
            >
              <option value="All">All statuses</option>
              {alertStatuses.map((s) => (
                <option key={s} value={s}>
                  {alertStatusLabels[s]}
                </option>
              ))}
            </select>

            {filtersActive && (
              <button
                type="button"
                onClick={clearFilters}
                className="rounded-lg border border-slate-300 px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
              >
                Clear filters
              </button>
            )}
          </div>
        </div>

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading alerts...
          </div>
        ) : loadError ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">
              Could not load alerts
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
        ) : alerts.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <Bell className="h-5 w-5 text-slate-400" />
            <p className="mt-2 text-sm font-medium text-slate-700">
              {filtersActive ? "No alerts match your filters" : "No alerts yet"}
            </p>
            <p className="mt-1 text-sm text-slate-500">
              {filtersActive
                ? "Try adjusting your search term or filter selections."
                : "Operational alerts will appear here when they are recorded."}
            </p>
            {filtersActive && (
              <button
                type="button"
                onClick={clearFilters}
                className="mt-4 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
              >
                Clear filters
              </button>
            )}
          </div>
        ) : (
          <>
            <div className="overflow-x-auto">
              <table className="w-full min-w-[960px] text-left text-sm">
                <thead>
                  <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                    <th className="py-2 pr-4 font-medium">Alert Code</th>
                    <th className="py-2 pr-4 font-medium">Title</th>
                    <th className="py-2 pr-4 font-medium">Category</th>
                    <th className="py-2 pr-4 font-medium">Severity</th>
                    <th className="py-2 pr-4 font-medium">Status</th>
                    <th className="py-2 pr-4 font-medium">Assigned To</th>
                    <th className="py-2 pr-4 font-medium">Created</th>
                    <th className="py-2 text-right font-medium">Details</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {alerts.map((alert) => (
                    <tr key={alert.id} className="hover:bg-slate-50">
                      <td className="whitespace-nowrap py-3 pr-4">
                        <Link
                          href={`/alerts/${alert.id}`}
                          className="font-medium text-blue-600 hover:underline"
                        >
                          {alert.alertCode}
                        </Link>
                      </td>
                      <td className="py-3 pr-4">
                        <Link
                          href={`/alerts/${alert.id}`}
                          className="font-medium text-slate-900 hover:text-blue-600"
                        >
                          {alert.title}
                        </Link>
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                        {alert.category}
                      </td>
                      <td className="py-3 pr-4">
                        <AlertSeverityBadge severity={alert.severity} />
                      </td>
                      <td className="py-3 pr-4">
                        <AlertStatusBadge status={alert.status} />
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                        {alert.assignedToRole ? (
                          <div>
                            <span className="font-medium text-slate-900">
                              {userRoleLabels[alert.assignedToRole]}
                            </span>
                            {alert.assignedToDisplayName && (
                              <span className="ml-1.5 text-xs text-slate-500">
                                ({alert.assignedToDisplayName})
                              </span>
                            )}
                          </div>
                        ) : (
                          <span className="text-slate-400">Unassigned</span>
                        )}
                      </td>
                      <td className="whitespace-nowrap py-3 pr-4 text-slate-500">
                        {formatDateTime(alert.createdAt)}
                      </td>
                      <td className="py-3 text-right">
                        <Link
                          href={`/alerts/${alert.id}`}
                          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-slate-600 hover:bg-slate-100 hover:text-slate-900"
                          aria-label={`View details for ${alert.alertCode}`}
                        >
                          <Eye className="h-3.5 w-3.5" />
                          View
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {/* Pagination bar */}
            <div className="mt-4 flex flex-col items-center justify-between gap-3 border-t border-slate-100 pt-4 sm:flex-row">
              <p className="text-xs text-slate-500">
                Showing {(page - 1) * PAGE_SIZE + 1}–
                {Math.min(page * PAGE_SIZE, totalCount)} of {totalCount}{" "}
                {totalCount === 1 ? "alert" : "alerts"}
              </p>
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setPage((p) => Math.max(1, p - 1))}
                  disabled={page <= 1 || loading}
                  className="inline-flex items-center gap-1 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <ChevronLeft className="h-3.5 w-3.5" />
                  Previous
                </button>
                <span className="text-xs font-medium text-slate-600">
                  Page {page} of {Math.max(1, totalPages)}
                </span>
                <button
                  type="button"
                  onClick={() =>
                    setPage((p) => (p < totalPages ? p + 1 : p))
                  }
                  disabled={page >= totalPages || loading}
                  className="inline-flex items-center gap-1 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  Next
                  <ChevronRight className="h-3.5 w-3.5" />
                </button>
              </div>
            </div>
          </>
        )}
      </section>
    </div>
  );
}
