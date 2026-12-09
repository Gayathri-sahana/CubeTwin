"use client";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  AlertCircle,
  AlertOctagon,
  AlertTriangle,
  CheckCircle2,
  Loader2,
  Package,
  Radio,
  RefreshCw,
  Search,
  ShieldAlert,
  Truck,
} from "lucide-react";
import AiInsightsPanel from "@/components/control-tower/AiInsightsPanel";
import AskControlTowerPanel from "@/components/control-tower/AskControlTowerPanel";
import ContextRecommendationsPanel from "@/components/control-tower/ContextRecommendationsPanel";
import ExceptionDetailDrawer from "@/components/control-tower/ExceptionDetailDrawer";
import OperationalBriefPanel from "@/components/control-tower/OperationalBriefPanel";
import {
  EntityTypeBadge,
  HealthStatusBadge,
  SeverityBadge,
} from "@/components/control-tower/SeverityBadge";
import {
  getControlTowerException,
  getControlTowerExceptions,
  getControlTowerOverview,
  getControlTowerRecommendations,
} from "@/lib/api/control-tower";
import {
  controlTowerSeverities,
  type ControlTowerException,
  type ControlTowerOverview,
  type ControlTowerRecommendationsResponse,
  type ControlTowerSeverity,
} from "@/lib/types/control-tower";
import { useAuth } from "@/components/auth/AuthProvider";
import { shouldRunControlTowerPollingFallback } from "@/lib/signalr/control-tower-connection";
import { useControlTowerRealtime } from "@/lib/signalr/useControlTowerRealtime";
import {
  canConnectControlTowerRealtime,
  isSupervisorOrAdmin,
} from "@/lib/utils/auth-helpers";
import {
  CONTROL_TOWER_ENTITY_TYPES,
  filterControlTowerExceptions,
  formatEntityTypeLabel,
  getAvailableControlTowerCategories,
  parseCorrelatedAlertTags,
} from "@/lib/utils/control-tower-filters";

const POLL_INTERVAL_MS = 45_000;

function formatTimestamp(iso: string | Date): string {
  const date = typeof iso === "string" ? new Date(iso) : iso;
  return Number.isNaN(date.getTime()) ? String(iso) : date.toLocaleString();
}

export default function ControlTowerPage() {
  const { user, status: authStatus } = useAuth();
  const realtimeEnabled = canConnectControlTowerRealtime(authStatus, user);
  const canUseControlTowerAi = isSupervisorOrAdmin(user);

  const [overview, setOverview] = useState<ControlTowerOverview | null>(null);
  const [recommendations, setRecommendations] =
    useState<ControlTowerRecommendationsResponse | null>(null);
  const [exceptions, setExceptions] = useState<ControlTowerException[]>([]);
  const [selectedException, setSelectedException] =
    useState<ControlTowerException | null>(null);
  const [loadingDetail, setLoadingDetail] = useState(false);

  const [severityFilter, setSeverityFilter] = useState<
    ControlTowerSeverity | ""
  >("");
  const [categoryFilter, setCategoryFilter] = useState("");
  const [entityTypeFilter, setEntityTypeFilter] = useState("");
  const [searchQuery, setSearchQuery] = useState("");

  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState("");
  const [lastRefreshedAt, setLastRefreshedAt] = useState<Date | null>(null);

  const inFlightRef = useRef(false);
  const filtersInitializedRef = useRef(false);
  const fetchControlTowerRef = useRef<() => Promise<void>>(null!);

  const fetchControlTower = useCallback(async () => {
    const [ovRes, exRes, recRes] = await Promise.allSettled([
      getControlTowerOverview(),
      getControlTowerExceptions({
        severity: severityFilter,
        category: categoryFilter,
        entityType: entityTypeFilter,
      }),
      getControlTowerRecommendations(),
    ]);

    const failures: string[] = [];
    if (ovRes.status === "fulfilled") {
      setOverview(ovRes.value);
    } else {
      failures.push("overview");
    }

    if (exRes.status === "fulfilled") {
      setExceptions(exRes.value);
    } else {
      failures.push("exceptions");
    }

    if (recRes.status === "fulfilled") {
      setRecommendations(recRes.value);
    } else {
      failures.push("recommendations");
    }

    if (failures.length < 3) {
      setLastRefreshedAt(new Date());
    }

    if (failures.length === 3) {
      setError("Could not load Control Tower operational data.");
    } else if (failures.length > 0) {
      setError(
        `Partial Control Tower load: could not refresh ${failures.join(", ")}.`,
      );
    } else {
      setError("");
    }
  }, [severityFilter, categoryFilter, entityTypeFilter]);

  useEffect(() => {
    fetchControlTowerRef.current = fetchControlTower;
  }, [fetchControlTower]);

  const triggerBackgroundRefresh = useCallback(() => {
    if (inFlightRef.current) return;
    inFlightRef.current = true;
    fetchControlTowerRef
      .current()
      .catch(() => {
        // Keep current view if a background realtime refresh fails
      })
      .finally(() => {
        setLoading(false);
        inFlightRef.current = false;
      });
  }, []);

  const { connectionState, lastEvent } = useControlTowerRealtime({
    enabled: realtimeEnabled,
    onUpdate: triggerBackgroundRefresh,
    onReconnected: triggerBackgroundRefresh,
  });

  async function handleManualRefresh() {
    if (inFlightRef.current) return;
    inFlightRef.current = true;
    setRefreshing(true);
    try {
      await fetchControlTower();
    } finally {
      setLoading(false);
      setRefreshing(false);
      inFlightRef.current = false;
    }
  }

  // Initial full load on mount (StrictMode-safe: never skipped by stale inFlightRef).
  useEffect(() => {
    let cancelled = false;
    fetchControlTowerRef
      .current()
      .finally(() => {
        if (!cancelled) {
          setLoading(false);
          setRefreshing(false);
        }
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // Fallback 45s polling only when SignalR is not Connected (does not re-run initial fetch).
  useEffect(() => {
    if (!shouldRunControlTowerPollingFallback(connectionState)) return;
    const timer = window.setInterval(() => {
      if (inFlightRef.current) return;
      inFlightRef.current = true;
      fetchControlTowerRef
        .current()
        .finally(() => {
          inFlightRef.current = false;
        });
    }, POLL_INTERVAL_MS);
    return () => {
      window.clearInterval(timer);
    };
  }, [connectionState]);

  // Refetch only exceptions when exception-only filters change.
  useEffect(() => {
    if (!filtersInitializedRef.current) {
      filtersInitializedRef.current = true;
      return;
    }
    let cancelled = false;
    getControlTowerExceptions({
      severity: severityFilter,
      category: categoryFilter,
      entityType: entityTypeFilter,
    })
      .then((exList) => {
        if (!cancelled) {
          setExceptions(exList);
        }
      })
      .catch((err) => {
        if (!cancelled) {
          setError(
            err instanceof Error
              ? err.message
              : "Could not load filtered Control Tower exceptions.",
          );
        }
      });
    return () => {
      cancelled = true;
    };
  }, [severityFilter, categoryFilter, entityTypeFilter]);

  async function handleSelectException(item: ControlTowerException) {
    setSelectedException(item);
    setLoadingDetail(true);
    try {
      const fresh = await getControlTowerException(item.id);
      setSelectedException(fresh);
    } catch {
      // Keep the selected feed item visible if detail refresh fails (e.g. resolved between polls)
    } finally {
      setLoadingDetail(false);
    }
  }

  const availableCategories = useMemo(
    () => getAvailableControlTowerCategories(exceptions),
    [exceptions],
  );

  const availableEntityTypes = CONTROL_TOWER_ENTITY_TYPES;

  const visibleExceptions = useMemo(
    () =>
      filterControlTowerExceptions(exceptions, {
        searchQuery,
      }),
    [exceptions, searchQuery],
  );

  const hasActiveFilters =
    severityFilter !== "" ||
    categoryFilter !== "" ||
    entityTypeFilter !== "" ||
    searchQuery.trim() !== "";

  function clearFilters() {
    setSeverityFilter("");
    setCategoryFilter("");
    setEntityTypeFilter("");
    setSearchQuery("");
  }

  const kpiCards = overview
    ? [
        {
          label: "Total Exceptions",
          value: overview.totalExceptions,
          icon: AlertCircle,
          accent: "bg-slate-100 text-slate-700",
        },
        {
          label: "Critical Issues",
          value: overview.criticalCount,
          icon: AlertOctagon,
          accent: "bg-red-50 text-red-600",
        },
        {
          label: "High Priority",
          value: overview.highCount,
          icon: ShieldAlert,
          accent: "bg-orange-50 text-orange-600",
        },
        {
          label: "Warnings",
          value: overview.warningCount,
          icon: AlertTriangle,
          accent: "bg-amber-50 text-amber-600",
        },
        {
          label: "Affected Parcels",
          value: overview.affectedParcelCount,
          icon: Package,
          accent: "bg-blue-50 text-blue-600",
        },
        {
          label: "Affected Trucks",
          value: overview.affectedTruckCount,
          icon: Truck,
          accent: "bg-indigo-50 text-indigo-600",
        },
      ]
    : [];

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      {/* Header */}
      <section className="flex flex-col justify-between gap-4 rounded-xl border border-slate-200 bg-white p-5 shadow-sm sm:flex-row sm:items-center">
        <div>
          <div className="flex flex-wrap items-center gap-3">
            <h1 className="text-xl font-semibold text-slate-900">
              AI Control Tower
            </h1>
            {overview && (
              <HealthStatusBadge status={overview.overallHealthStatus} />
            )}
            <span
              className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs font-medium ${
                connectionState === "Connected"
                  ? "border-emerald-200 bg-emerald-50 text-emerald-700"
                  : connectionState === "Reconnecting"
                    ? "border-amber-200 bg-amber-50 text-amber-800"
                    : "border-slate-200 bg-slate-100 text-slate-600"
              }`}
            >
              <Radio className="h-3 w-3" />
              {connectionState}
            </span>
          </div>
          <p className="mt-1 text-sm text-slate-500">
            Operational Intelligence &amp; Exception Monitoring
          </p>
          <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-slate-500">
            <span>
              Last analyzed:{" "}
              {overview ? formatTimestamp(overview.analyzedAtUtc) : "—"}
            </span>
            <span>
              Last refresh:{" "}
              {lastRefreshedAt ? formatTimestamp(lastRefreshedAt) : "—"}
              {connectionState === "Connected"
                ? " (live SignalR)"
                : " (45s fallback polling)"}
            </span>
          </div>
          {lastEvent && (
            <p className="mt-1.5 text-xs text-blue-700">
              Live update: {lastEvent.message} ({formatTimestamp(lastEvent.occurredAtUtc)})
            </p>
          )}
        </div>

        <button
          type="button"
          onClick={() => void handleManualRefresh()}
          disabled={refreshing}
          className="inline-flex shrink-0 items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
        >
          <RefreshCw
            className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
          />
          {refreshing ? "Refreshing..." : "Refresh"}
        </button>
      </section>

      {error && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          <span>{error}</span>
          <button
            type="button"
            onClick={() => void handleManualRefresh()}
            className="rounded-md border border-red-300 bg-white px-3 py-1 text-xs font-medium text-red-700 hover:bg-red-100"
          >
            Retry
          </button>
        </div>
      )}

      {loading ? (
        <div className="flex h-56 items-center justify-center rounded-xl border border-slate-200 bg-white text-sm text-slate-500 shadow-sm">
          <Loader2 className="mr-2 h-5 w-5 animate-spin text-blue-600" />
          Analyzing live hub operations...
        </div>
      ) : (
        <>
          {/* KPI Cards */}
          {overview && (
            <section className="grid grid-cols-2 gap-4 sm:grid-cols-3 xl:grid-cols-6">
              {kpiCards.map(({ label, value, icon: Icon, accent }) => (
                <div
                  key={label}
                  className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm"
                >
                  <div className="flex items-center justify-between gap-2">
                    <p className="text-xs font-medium text-slate-500">
                      {label}
                    </p>
                    <div className={`rounded-lg p-1.5 ${accent}`}>
                      <Icon className="h-4 w-4" />
                    </div>
                  </div>
                  <p className="mt-2.5 text-2xl font-semibold text-slate-900">
                    {value}
                  </p>
                </div>
              ))}
            </section>
          )}

          {/* AI Operational Brief */}
          {overview && <OperationalBriefPanel overview={overview} />}

          {/* Gemini AI Insights */}
          {overview && (
            <AiInsightsPanel
              insight={overview.llmInsight}
              totalExceptions={overview.totalExceptions}
              loading={refreshing}
              exceptions={exceptions}
              onSelectExceptionById={(exceptionId) => {
                const match = exceptions.find((e) => e.id === exceptionId);
                if (match) void handleSelectException(match);
              }}
            />
          )}

          {/* Context-Aware Recommendations */}
          <ContextRecommendationsPanel
            recommendations={recommendations}
            loading={refreshing}
          />

          {/* Ask Control Tower AI (Administrator and Supervisor only) */}
          {canUseControlTowerAi && <AskControlTowerPanel />}

          {/* Exception Feed */}
          <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
            <div className="mb-4 flex flex-col justify-between gap-3 sm:flex-row sm:items-center">
              <div>
                <h2 className="text-base font-semibold text-slate-900">
                  Exception Feed
                </h2>
                <p className="text-xs text-slate-500">
                  Select any exception to inspect root cause, impact assessment,
                  and recommended module actions.
                </p>
              </div>
              {hasActiveFilters && (
                <button
                  type="button"
                  onClick={clearFilters}
                  className="self-start rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 sm:self-auto"
                >
                  Clear filters
                </button>
              )}
            </div>

            {/* Filters */}
            <div className="mb-4 grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <label className="relative block">
                <Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-400" />
                <input
                  type="search"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="Search entity or summary..."
                  className="w-full rounded-lg border border-slate-300 bg-white py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
                />
              </label>

              <select
                aria-label="Filter by severity"
                value={severityFilter}
                onChange={(e) =>
                  setSeverityFilter(
                    e.target.value as ControlTowerSeverity | "",
                  )
                }
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
              >
                <option value="">All severities</option>
                {controlTowerSeverities.map((sev) => (
                  <option key={sev} value={sev}>
                    {sev}
                  </option>
                ))}
              </select>

              <select
                aria-label="Filter by category"
                value={categoryFilter}
                onChange={(e) => setCategoryFilter(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
              >
                <option value="">All categories</option>
                {availableCategories.map((cat) => (
                  <option key={cat} value={cat}>
                    {cat}
                  </option>
                ))}
              </select>

              <select
                aria-label="Filter by entity type"
                value={entityTypeFilter}
                onChange={(e) => setEntityTypeFilter(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
              >
                <option value="">All entity types</option>
                {availableEntityTypes.map((et) => (
                  <option key={et} value={et}>
                    {formatEntityTypeLabel(et)}
                  </option>
                ))}
              </select>
            </div>

            {visibleExceptions.length === 0 ? (
              <div className="flex flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50/70 py-10 text-center">
                <CheckCircle2 className="h-8 w-8 text-emerald-500" />
                <p className="mt-2 text-sm font-medium text-slate-900">
                  {hasActiveFilters
                    ? "No exceptions match your active filters."
                    : "No operational exceptions detected."}
                </p>
                <p className="mt-1 text-xs text-slate-500">
                  {hasActiveFilters
                    ? "Try clearing or adjusting your filter criteria."
                    : "All parcels, trucks, routes, loading plans, and alerts are within normal thresholds."}
                </p>
              </div>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[760px] text-left text-sm">
                  <thead>
                    <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                      <th className="py-2.5 pr-4 font-medium">Severity</th>
                      <th className="py-2.5 pr-4 font-medium">Category</th>
                      <th className="py-2.5 pr-4 font-medium">Entity</th>
                      <th className="py-2.5 pr-4 font-medium">Summary</th>
                      <th className="py-2.5 pr-4 font-medium">Module</th>
                      <th className="py-2.5 font-medium">Detected</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {visibleExceptions.map((ex) => {
                      const isSelected = selectedException?.id === ex.id;
                      const correlatedAlerts = parseCorrelatedAlertTags(ex.rootCause);
                      return (
                        <tr
                          key={ex.id}
                          onClick={() => void handleSelectException(ex)}
                          className={`cursor-pointer transition-colors ${
                            isSelected ? "bg-blue-50/80" : "hover:bg-slate-50"
                          }`}
                        >
                          <td className="whitespace-nowrap py-3 pr-4">
                            <SeverityBadge severity={ex.severity} />
                          </td>
                          <td className="whitespace-nowrap py-3 pr-4 text-xs font-medium text-slate-700">
                            {ex.category}
                          </td>
                          <td className="whitespace-nowrap py-3 pr-4">
                            <div className="flex flex-wrap items-center gap-1.5">
                              <span className="font-semibold text-slate-900">
                                {ex.entityDisplayName}
                              </span>
                              <EntityTypeBadge entityType={ex.entityType} />
                              {correlatedAlerts.length > 0 && (
                                <span className="rounded bg-rose-50 px-1.5 py-0.5 text-[10px] font-medium text-rose-700 border border-rose-200">
                                  +{correlatedAlerts.length} alert{correlatedAlerts.length > 1 ? "s" : ""}
                                </span>
                              )}
                            </div>
                          </td>
                          <td className="max-w-md py-3 pr-4 text-xs text-slate-700">
                            {ex.summary}
                          </td>
                          <td className="whitespace-nowrap py-3 pr-4 text-xs font-medium text-blue-600">
                            {ex.relatedModule}
                          </td>
                          <td className="whitespace-nowrap py-3 text-xs text-slate-500">
                            {formatTimestamp(ex.detectedAtUtc)}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      )}

      <ExceptionDetailDrawer
        exception={selectedException}
        loadingDetail={loadingDetail}
        canExplainWithAi={canUseControlTowerAi}
        onClose={() => setSelectedException(null)}
      />
    </div>
  );
}
