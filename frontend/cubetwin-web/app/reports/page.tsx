"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertCircle,
  BarChart3,
  Boxes,
  Camera,
  CheckCircle2,
  Clock,
  Download,
  Loader2,
  Package,
  RefreshCw,
  Route as RouteIcon,
  ShieldAlert,
  Truck,
} from "lucide-react";
import {
  Area,
  AreaChart,
  Bar,
  BarChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import {
  downloadReportExport,
  getFleetUtilization,
  getParcelAnalytics,
  getReportSummary,
  getVisionAlertsAnalytics,
} from "@/lib/api/reports";
import type {
  DateRangePreset,
  FleetUtilizationResponse,
  ParcelAnalyticsResponse,
  ReportExportFormat,
  ReportExportType,
  ReportSummaryResponse,
  VisionAlertsAnalyticsResponse,
} from "@/lib/types/reports";
import {
  buildConfidenceChartData,
  buildStopOutcomeChartData,
  computeDateRangeFromPreset,
  formatKpiPct,
  formatMttrMinutes,
} from "@/lib/utils/reports-helpers";

const PRESET_OPTIONS: { value: DateRangePreset; label: string }[] = [
  { value: "7d", label: "Last 7 days" },
  { value: "30d", label: "Last 30 days" },
  { value: "90d", label: "Last 90 days" },
  { value: "all", label: "All time" },
  { value: "custom", label: "Custom range" },
];

const EXPORT_TARGETS: { type: ReportExportType; label: string }[] = [
  { type: "parcels", label: "Parcels" },
  { type: "trucks", label: "Trucks" },
  { type: "routes", label: "Routes" },
  { type: "loading-plans", label: "Loading Plans" },
  { type: "alerts", label: "Alerts" },
];

export default function ReportsAnalyticsPage() {
  const { user } = useAuth();
  const canViewFullReports = isSupervisorOrAdmin(user);

  const [preset, setPreset] = useState<DateRangePreset>("30d");
  const [customFrom, setCustomFrom] = useState("");
  const [customTo, setCustomTo] = useState("");

  const [summary, setSummary] = useState<ReportSummaryResponse | null>(null);
  const [parcels, setParcels] = useState<ParcelAnalyticsResponse | null>(null);
  const [fleet, setFleet] = useState<FleetUtilizationResponse | null>(null);
  const [visionAlerts, setVisionAlerts] =
    useState<VisionAlertsAnalyticsResponse | null>(null);

  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [exportBusyKey, setExportBusyKey] = useState<string | null>(null);
  const [exportMessage, setExportMessage] = useState("");
  const [exportError, setExportError] = useState("");

  const activeRange = useMemo(
    () => computeDateRangeFromPreset(preset, customFrom, customTo),
    [preset, customFrom, customTo],
  );

  const fetchAll = useCallback(async () => {
    if (activeRange.error) {
      return;
    }

    setLoading(true);
    setError("");
    try {
      const [sumRes, parcelRes, fleetRes, vaRes] = await Promise.all([
        getReportSummary(activeRange.from, activeRange.to),
        getParcelAnalytics(activeRange.from, activeRange.to),
        canViewFullReports
          ? getFleetUtilization(activeRange.from, activeRange.to)
          : Promise.resolve(null),
        canViewFullReports
          ? getVisionAlertsAnalytics(activeRange.from, activeRange.to)
          : Promise.resolve(null),
      ]);
      setSummary(sumRes);
      setParcels(parcelRes);
      setFleet(fleetRes);
      setVisionAlerts(vaRes);
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "Could not load Reports & Analytics data.",
      );
    } finally {
      setLoading(false);
    }
  }, [activeRange, canViewFullReports]);

  useEffect(() => {
    if (activeRange.error) {
      return;
    }
    let cancelled = false;
    Promise.all([
      getReportSummary(activeRange.from, activeRange.to),
      getParcelAnalytics(activeRange.from, activeRange.to),
      canViewFullReports
        ? getFleetUtilization(activeRange.from, activeRange.to)
        : Promise.resolve(null),
      canViewFullReports
        ? getVisionAlertsAnalytics(activeRange.from, activeRange.to)
        : Promise.resolve(null),
    ])
      .then(([sumRes, parcelRes, fleetRes, vaRes]) => {
        if (cancelled) return;
        setSummary(sumRes);
        setParcels(parcelRes);
        setFleet(fleetRes);
        setVisionAlerts(vaRes);
        setError("");
      })
      .catch((err) => {
        if (cancelled) return;
        setError(
          err instanceof Error
            ? err.message
            : "Could not load Reports & Analytics data.",
        );
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [activeRange, canViewFullReports]);

  const effectiveError = activeRange.error || error;

  async function handleExport(
    type: ReportExportType,
    format: ReportExportFormat,
  ) {
    if (!canViewFullReports || exportBusyKey || activeRange.error) return;
    const key = `${type}:${format}`;
    setExportBusyKey(key);
    setExportError("");
    setExportMessage("");
    try {
      const filename = await downloadReportExport(
        type,
        format,
        activeRange.from,
        activeRange.to,
      );
      setExportMessage(`Downloaded ${filename}.`);
    } catch (err) {
      setExportError(
        err instanceof Error ? err.message : "Could not export report.",
      );
    } finally {
      setExportBusyKey(null);
    }
  }

  const stopChartData = useMemo(
    () => (fleet ? buildStopOutcomeChartData(fleet) : []),
    [fleet],
  );
  const confidenceChartData = useMemo(
    () => (visionAlerts ? buildConfidenceChartData(visionAlerts) : []),
    [visionAlerts],
  );

  const kpiCards = summary
    ? [
        {
          label: "Delivery Completion Rate",
          value: formatKpiPct(summary.deliveryCompletionRatePct),
          sub: `${summary.deliveredParcels} of ${summary.totalParcels} parcels`,
          icon: CheckCircle2,
          accent: "bg-emerald-50 text-emerald-600",
        },
        {
          label: "Delivery Exception Rate",
          value: formatKpiPct(summary.deliveryExceptionRatePct),
          sub: `${summary.exceptionParcels} exception parcel(s)`,
          icon: AlertCircle,
          accent: "bg-red-50 text-red-600",
        },
        {
          label: "Fleet Weight Utilization",
          value: formatKpiPct(summary.fleetWeightUtilizationPct),
          sub: `${summary.activeAssignedWeightKg} / ${summary.totalFleetWeightCapacityKg} kg`,
          icon: Truck,
          accent: "bg-blue-50 text-blue-600",
        },
        {
          label: "Avg Load Plan Volume Util.",
          value: formatKpiPct(summary.avgLoadPlanVolumeUtilizationPct),
          sub: `${summary.confirmedOrDispatchedPlanCount} confirmed/dispatched plans`,
          icon: Boxes,
          accent: "bg-indigo-50 text-indigo-600",
        },
        {
          label: "Load Plan Placement Success",
          value: formatKpiPct(summary.loadPlanPlacementSuccessRatePct),
          sub: "Placed vs total items in active plans",
          icon: Package,
          accent: "bg-violet-50 text-violet-600",
        },
        {
          label: "Route Completion Rate",
          value: formatKpiPct(summary.routeCompletionRatePct),
          sub: `${summary.completedRouteCount} of ${summary.nonCancelledRouteCount} non-cancelled`,
          icon: RouteIcon,
          accent: "bg-sky-50 text-sky-600",
        },
        {
          label: "Conveyor Vision Verification",
          value: formatKpiPct(summary.visionVerificationRatePct),
          sub: `${summary.verifiedImageParcelCount} of ${summary.imageParcelCount} image parcels`,
          icon: Camera,
          accent: "bg-cyan-50 text-cyan-600",
        },
        {
          label: "Active Alerts",
          value: String(summary.activeAlertCount),
          sub: `${summary.resolvedAlertCount} resolved · ${summary.totalAlertCount} total`,
          icon: ShieldAlert,
          accent: "bg-amber-50 text-amber-600",
        },
        {
          label: "Mean Time to Resolve (MTTR)",
          value: formatMttrMinutes(summary.meanTimeToResolveMinutes),
          sub: "Average across resolved alerts",
          icon: Clock,
          accent: "bg-slate-100 text-slate-700",
        },
      ]
    : [];

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      {/* Header & Date Filters */}
      <section className="flex flex-col gap-4 rounded-xl border border-slate-200 bg-white p-5 shadow-sm lg:flex-row lg:items-center lg:justify-between">
        <div>
          <div className="flex items-center gap-2.5">
            <BarChart3 className="h-5 w-5 text-blue-600" />
            <h1 className="text-xl font-semibold text-slate-900">
              Reports &amp; Analytics
            </h1>
          </div>
          <p className="mt-1 text-sm text-slate-500">
            Live operational KPIs, fleet &amp; route utilization, Conveyor Vision funnels, and exportable datasets.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {PRESET_OPTIONS.map((opt) => (
            <button
              key={opt.value}
              type="button"
              onClick={() => setPreset(opt.value)}
              className={`rounded-lg px-3 py-1.5 text-xs font-medium transition-colors ${
                preset === opt.value
                  ? "bg-blue-600 text-white"
                  : "border border-slate-200 bg-white text-slate-700 hover:bg-slate-50"
              }`}
            >
              {opt.label}
            </button>
          ))}
          <button
            type="button"
            onClick={() => void fetchAll()}
            disabled={loading}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${loading ? "animate-spin" : ""}`} />
            Refresh
          </button>
        </div>
      </section>

      {preset === "custom" && (
        <section className="flex flex-wrap items-end gap-4 rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
          <label className="block">
            <span className="mb-1 block text-xs font-medium text-slate-600">
              From (UTC)
            </span>
            <input
              type="date"
              value={customFrom}
              onChange={(e) => setCustomFrom(e.target.value)}
              className="rounded-lg border border-slate-300 px-3 py-1.5 text-sm text-slate-900"
            />
          </label>
          <label className="block">
            <span className="mb-1 block text-xs font-medium text-slate-600">
              To (UTC)
            </span>
            <input
              type="date"
              value={customTo}
              onChange={(e) => setCustomTo(e.target.value)}
              className="rounded-lg border border-slate-300 px-3 py-1.5 text-sm text-slate-900"
            />
          </label>
        </section>
      )}

      {/* Export Bar (Administrator and Supervisor only) */}
      {canViewFullReports && (
        <section className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-2 text-sm font-semibold text-slate-800">
              <Download className="h-4 w-4 text-blue-600" />
              Export Operational Reports
            </div>
            <div className="flex flex-wrap gap-2">
              {EXPORT_TARGETS.map(({ type, label }) => (
                <div
                  key={type}
                  className="inline-flex items-center rounded-lg border border-slate-200 bg-slate-50 p-1 text-xs"
                >
                  <span className="px-2 font-medium text-slate-700">{label}</span>
                  {(["csv", "json"] as ReportExportFormat[]).map((fmt) => {
                    const key = `${type}:${fmt}`;
                    const busy = exportBusyKey === key;
                    return (
                      <button
                        key={fmt}
                        type="button"
                        disabled={exportBusyKey !== null || Boolean(activeRange.error)}
                        onClick={() => void handleExport(type, fmt)}
                        className="ml-1 rounded px-2 py-1 font-medium uppercase text-blue-700 hover:bg-blue-100 disabled:opacity-50"
                      >
                        {busy ? "..." : fmt}
                      </button>
                    );
                  })}
                </div>
              ))}
            </div>
          </div>
          {exportMessage && (
            <p role="status" className="mt-2 text-xs text-emerald-700">
              {exportMessage}
            </p>
          )}
          {exportError && (
            <p role="alert" className="mt-2 text-xs text-red-700">
              {exportError}
            </p>
          )}
        </section>
      )}

      {loading && !summary ? (
        <div className="flex min-h-64 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading analytics from CubeTwin database...
        </div>
      ) : effectiveError ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-7 w-7 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-900">
            Could not load analytics
          </p>
          <p className="mt-1 text-xs text-red-700">{effectiveError}</p>
          <button
            type="button"
            onClick={() => void fetchAll()}
            className="mt-4 rounded-lg bg-red-600 px-4 py-2 text-xs font-medium text-white hover:bg-red-700"
          >
            Retry
          </button>
        </div>
      ) : (
        <>
          {/* KPI Summary Cards */}
          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {kpiCards.map(({ label, value, sub, icon: Icon, accent }) => (
              <div
                key={label}
                className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"
              >
                <div className="flex items-start justify-between">
                  <p className="text-xs font-medium uppercase tracking-wide text-slate-500">
                    {label}
                  </p>
                  <div className={`rounded-lg p-2 ${accent}`}>
                    <Icon className="h-4 w-4" />
                  </div>
                </div>
                <p className="mt-2 text-2xl font-semibold text-slate-900">
                  {value}
                </p>
                <p className="mt-1 text-xs text-slate-500">{sub}</p>
              </div>
            ))}
          </section>

          {/* Parcel Analytics */}
          {parcels && (
            <section className="space-y-4 rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
              <div>
                <h2 className="text-base font-semibold text-slate-900">
                  Parcel Analytics ({parcels.totalParcels} parcels)
                </h2>
                <p className="mt-0.5 text-xs text-slate-500">
                  {parcels.timestampNote}
                </p>
              </div>

              {parcels.totalParcels === 0 ? (
                <p className="rounded-lg border border-dashed border-slate-200 bg-slate-50 p-6 text-center text-xs text-slate-500">
                  No parcels recorded in the selected date range.
                </p>
              ) : (
                <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
                  <div>
                    <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                      Daily Parcel Intake Trend
                    </h3>
                    <div className="h-64 w-full">
                      <ResponsiveContainer width="100%" height="100%">
                        <AreaChart data={parcels.dailyIntakeTrends}>
                          <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                          <XAxis dataKey="date" tick={{ fontSize: 11 }} />
                          <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
                          <Tooltip />
                          <Area
                            type="monotone"
                            dataKey="intakeCount"
                            name="Intake"
                            stroke="#2563eb"
                            fill="#93c5fd"
                            fillOpacity={0.35}
                          />
                        </AreaChart>
                      </ResponsiveContainer>
                    </div>
                  </div>

                  <div>
                    <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                      Parcel Status Distribution
                    </h3>
                    <div className="h-64 w-full">
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={parcels.statusBreakdown}>
                          <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                          <XAxis dataKey="key" tick={{ fontSize: 11 }} />
                          <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
                          <Tooltip />
                          <Bar dataKey="count" name="Parcels" fill="#0284c7" radius={[4, 4, 0, 0]} />
                        </BarChart>
                      </ResponsiveContainer>
                    </div>
                  </div>

                  <div>
                    <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                      Category Distribution
                    </h3>
                    <div className="overflow-x-auto rounded-lg border border-slate-200">
                      <table className="w-full text-left text-xs">
                        <thead className="bg-slate-50 text-slate-500">
                          <tr>
                            <th className="px-3 py-2 font-medium">Category</th>
                            <th className="px-3 py-2 font-medium">Parcels</th>
                            <th className="px-3 py-2 font-medium">Weight (kg)</th>
                            <th className="px-3 py-2 font-medium">Volume (m³)</th>
                          </tr>
                        </thead>
                        <tbody className="divide-y divide-slate-100">
                          {parcels.categoryDistribution.map((c) => (
                            <tr key={c.category}>
                              <td className="px-3 py-2 font-medium text-slate-900">{c.category}</td>
                              <td className="px-3 py-2 text-slate-700">{c.count}</td>
                              <td className="px-3 py-2 text-slate-700">{c.totalWeightKg}</td>
                              <td className="px-3 py-2 text-slate-700">{c.totalVolumeM3}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>

                  <div>
                    <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                      Top Destinations
                    </h3>
                    <div className="overflow-x-auto rounded-lg border border-slate-200">
                      <table className="w-full text-left text-xs">
                        <thead className="bg-slate-50 text-slate-500">
                          <tr>
                            <th className="px-3 py-2 font-medium">Destination</th>
                            <th className="px-3 py-2 font-medium">Total</th>
                            <th className="px-3 py-2 font-medium">Delivered</th>
                            <th className="px-3 py-2 font-medium">Exceptions</th>
                          </tr>
                        </thead>
                        <tbody className="divide-y divide-slate-100">
                          {parcels.destinationDistribution.map((d) => (
                            <tr key={d.destination}>
                              <td className="px-3 py-2 font-medium text-slate-900">{d.destination}</td>
                              <td className="px-3 py-2 text-slate-700">{d.count}</td>
                              <td className="px-3 py-2 text-emerald-700">{d.deliveredCount}</td>
                              <td className="px-3 py-2 text-red-700">{d.exceptionCount}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                </div>
              )}
            </section>
          )}

          {/* Fleet & Route Analytics */}
          {canViewFullReports && fleet && (
            <section className="space-y-4 rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div>
                  <h2 className="text-base font-semibold text-slate-900">
                    Fleet &amp; Route Analytics
                  </h2>
                  <p className="mt-0.5 text-xs text-slate-500">
                    Route Completion: {formatKpiPct(fleet.routeCompletionRatePct)} · Stop Completion: {formatKpiPct(fleet.stopCompletionRatePct)} · On-Time Arrival: {formatKpiPct(fleet.onTimeStopArrivalRatePct)}
                  </p>
                </div>
              </div>

              <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
                <div>
                  <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                    Per-Truck Weight Utilization (%)
                  </h3>
                  {fleet.trucks.length === 0 ? (
                    <p className="rounded-lg border border-dashed border-slate-200 bg-slate-50 p-6 text-center text-xs text-slate-500">
                      No trucks configured.
                    </p>
                  ) : (
                    <div className="h-64 w-full">
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={fleet.trucks}>
                          <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                          <XAxis dataKey="truckCode" tick={{ fontSize: 11 }} />
                          <YAxis domain={[0, 100]} tick={{ fontSize: 11 }} />
                          <Tooltip />
                          <Bar
                            dataKey="weightUtilizationPct"
                            name="Weight Util %"
                            fill="#4f46e5"
                            radius={[4, 4, 0, 0]}
                          />
                        </BarChart>
                      </ResponsiveContainer>
                    </div>
                  )}
                </div>

                <div>
                  <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                    Stop Completion vs Skipped Breakdown
                  </h3>
                  <div className="h-64 w-full">
                    <ResponsiveContainer width="100%" height="100%">
                      <BarChart data={stopChartData}>
                        <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                        <XAxis dataKey="name" tick={{ fontSize: 11 }} />
                        <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
                        <Tooltip />
                        <Bar dataKey="count" name="Stops" fill="#0d9488" radius={[4, 4, 0, 0]} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                </div>
              </div>

              {fleet.trucks.length > 0 && (
                <div className="overflow-x-auto rounded-lg border border-slate-200">
                  <table className="w-full text-left text-xs">
                    <thead className="bg-slate-50 text-slate-500">
                      <tr>
                        <th className="px-3 py-2 font-medium">Truck</th>
                        <th className="px-3 py-2 font-medium">Status</th>
                        <th className="px-3 py-2 font-medium">Assigned / Max (kg)</th>
                        <th className="px-3 py-2 font-medium">Available (kg)</th>
                        <th className="px-3 py-2 font-medium">Weight Util.</th>
                        <th className="px-3 py-2 font-medium">Avg Plan Vol. Util.</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-100">
                      {fleet.trucks.map((t) => (
                        <tr key={t.truckId}>
                          <td className="px-3 py-2 font-medium text-slate-900">
                            {t.truckCode} <span className="text-slate-500">({t.truckType})</span>
                          </td>
                          <td className="px-3 py-2 text-slate-700">{t.status}</td>
                          <td className="px-3 py-2 text-slate-700">
                            {t.activeAssignedWeightKg} / {t.maxWeightCapacityKg} kg
                          </td>
                          <td className="px-3 py-2 text-emerald-700">
                            {t.remainingWeightCapacityKg} kg
                          </td>
                          <td className="px-3 py-2 text-slate-700">
                            {formatKpiPct(t.weightUtilizationPct)}
                          </td>
                          <td className="px-3 py-2 text-slate-700">
                            {formatKpiPct(t.avgPlanVolumeUtilizationPct)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          )}

          {/* Conveyor Vision & Alerts */}
          {canViewFullReports && visionAlerts && (
            <section className="space-y-4 rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div>
                  <h2 className="text-base font-semibold text-slate-900">
                    Conveyor Vision &amp; Alerts
                  </h2>
                  <p className="mt-0.5 text-xs text-slate-500">
                    Avg AI Confidence: {formatKpiPct(visionAlerts.confidenceDistribution.averageConfidencePct)} · Alert MTTR: {formatMttrMinutes(visionAlerts.meanTimeToResolveMinutes)}
                  </p>
                </div>
              </div>

              <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
                <div>
                  <h3 className="mb-2 text-xs font-semibold uppercase text-slate-600">
                    AI Confidence Distribution
                  </h3>
                  <div className="h-64 w-full">
                    <ResponsiveContainer width="100%" height="100%">
                      <BarChart data={confidenceChartData}>
                        <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                        <XAxis dataKey="bucket" tick={{ fontSize: 11 }} />
                        <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
                        <Tooltip />
                        <Bar dataKey="count" name="Parcels" fill="#0891b2" radius={[4, 4, 0, 0]} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                </div>

                <div className="space-y-4">
                  <div className="rounded-lg border border-slate-200 bg-slate-50 p-4 text-xs">
                    <h3 className="font-semibold uppercase text-slate-600">
                      Vision Verification Funnel ({visionAlerts.verificationFunnel.totalImageParcels} IMAGE parcels)
                    </h3>
                    <div className="mt-2 grid grid-cols-3 gap-2 text-center">
                      <div className="rounded bg-white p-2 border border-slate-200">
                        <p className="text-slate-500">Pending</p>
                        <p className="mt-0.5 text-base font-semibold text-slate-900">
                          {visionAlerts.verificationFunnel.pendingCount}
                        </p>
                      </div>
                      <div className="rounded bg-white p-2 border border-slate-200">
                        <p className="text-slate-500">Estimated</p>
                        <p className="mt-0.5 text-base font-semibold text-amber-700">
                          {visionAlerts.verificationFunnel.estimatedCount}
                        </p>
                      </div>
                      <div className="rounded bg-white p-2 border border-slate-200">
                        <p className="text-slate-500">Verified</p>
                        <p className="mt-0.5 text-base font-semibold text-emerald-700">
                          {visionAlerts.verificationFunnel.verifiedCount}
                        </p>
                      </div>
                    </div>
                  </div>

                  <div className="grid grid-cols-2 gap-3 text-xs">
                    <div className="rounded-lg border border-slate-200 p-3">
                      <h4 className="font-semibold uppercase text-slate-600">
                        Registration Methods
                      </h4>
                      <ul className="mt-2 space-y-1">
                        {visionAlerts.registrationMethodBreakdown.map((m) => (
                          <li key={m.key} className="flex justify-between text-slate-700">
                            <span>{m.key}</span>
                            <span className="font-medium">
                              {m.count} ({m.sharePct}%)
                            </span>
                          </li>
                        ))}
                      </ul>
                    </div>

                    <div className="rounded-lg border border-slate-200 p-3">
                      <h4 className="font-semibold uppercase text-slate-600">
                        Alert Severities ({visionAlerts.totalAlerts})
                      </h4>
                      {visionAlerts.alertSeverityBreakdown.length === 0 ? (
                        <p className="mt-2 text-slate-500">No alerts in range.</p>
                      ) : (
                        <ul className="mt-2 space-y-1">
                          {visionAlerts.alertSeverityBreakdown.map((a) => (
                            <li key={a.key} className="flex justify-between text-slate-700">
                              <span>{a.key}</span>
                              <span className="font-medium">
                                {a.count} ({a.sharePct}%)
                              </span>
                            </li>
                          ))}
                        </ul>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            </section>
          )}
        </>
      )}
    </div>
  );
}
