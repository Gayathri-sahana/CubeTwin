"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import {
  AlertCircle,
  AlertOctagon,
  AlertTriangle,
  ArrowRight,
  Bell,
  Info,
  Loader2,
  RefreshCw,
  ShieldAlert,
  SlidersHorizontal,
  type LucideIcon,
} from "lucide-react";
import { getAlerts, getAlertSummary } from "@/lib/api/alerts";
import type { AlertSummary, AlertSummaryItem } from "@/lib/types/alert";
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

export default function AlertsDashboardPage() {
  const [summary, setSummary] = useState<AlertSummary | null>(null);
  const [recentAlerts, setRecentAlerts] = useState<AlertSummaryItem[]>([]);
  const [totalAlerts, setTotalAlerts] = useState(0);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [loadError, setLoadError] = useState("");

  const loadDashboard = useCallback(async () => {
    try {
      const [summaryData, alertsPage] = await Promise.all([
        getAlertSummary(),
        getAlerts({ page: 1, pageSize: 10 }),
      ]);
      setSummary(summaryData);
      setRecentAlerts(alertsPage.items);
      setTotalAlerts(alertsPage.totalCount);
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load alerts dashboard."));
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    Promise.all([getAlertSummary(), getAlerts({ page: 1, pageSize: 10 })])
      .then(([summaryData, alertsPage]) => {
        if (!cancelled) {
          setSummary(summaryData);
          setRecentAlerts(alertsPage.items);
          setTotalAlerts(alertsPage.totalCount);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(errorText(error, "Could not load alerts dashboard."));
        }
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
    loadDashboard();
  }

  function handleRefresh() {
    if (loading || refreshing) return;
    setRefreshing(true);
    loadDashboard();
  }

  const summaryCards: {
    title: string;
    value: number;
    icon: LucideIcon;
    iconBoxClass: string;
  }[] = [
    {
      title: "Total Active Alerts",
      value: summary?.activeCount ?? 0,
      icon: Bell,
      iconBoxClass: "bg-blue-50 text-blue-600",
    },
    {
      title: "Critical Alerts",
      value: summary?.criticalActiveCount ?? 0,
      icon: AlertOctagon,
      iconBoxClass: "bg-red-50 text-red-600",
    },
    {
      title: "High Alerts",
      value: summary?.highActiveCount ?? 0,
      icon: ShieldAlert,
      iconBoxClass: "bg-orange-50 text-orange-600",
    },
    {
      title: "Medium Alerts",
      value: summary?.mediumActiveCount ?? 0,
      icon: AlertTriangle,
      iconBoxClass: "bg-amber-50 text-amber-600",
    },
    {
      title: "Low Alerts",
      value: summary?.lowActiveCount ?? 0,
      icon: Info,
      iconBoxClass: "bg-slate-100 text-slate-600",
    },
  ];

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            Alerts Dashboard
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Monitor active operational alerts and recent hub incidents across
            CubeTwin.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleRefresh}
            disabled={loading || refreshing}
            className="inline-flex items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
            aria-label="Refresh alerts dashboard"
          >
            <RefreshCw
              className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
            />
            Refresh
          </button>
          <Link
            href="/alerts/manage"
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
          >
            <SlidersHorizontal className="h-4 w-4" />
            Manage Alerts
          </Link>
        </div>
      </section>

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-5">
        {summaryCards.map(({ title, value, icon: Icon, iconBoxClass }) => (
          <div
            key={title}
            className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"
          >
            <div className="flex items-start justify-between gap-2">
              <p className="text-sm font-medium text-slate-500">{title}</p>
              <div className={`rounded-lg p-2 ${iconBoxClass}`}>
                <Icon className="h-5 w-5" />
              </div>
            </div>
            <p className="mt-3 text-2xl font-semibold text-slate-900">
              {loading || loadError ? "–" : value}
            </p>
          </div>
        ))}
      </section>

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between">
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              Recent Alerts
            </h2>
            <p className="text-xs text-slate-500">
              Latest operational alerts recorded by the backend.
            </p>
          </div>
          {!loading && !loadError && (
            <div className="flex items-center gap-3">
              <p className="text-sm text-slate-500">
                {recentAlerts.length === totalAlerts
                  ? `${totalAlerts} ${totalAlerts === 1 ? "alert" : "alerts"}`
                  : `Showing ${recentAlerts.length} of ${totalAlerts} alerts`}
              </p>
              <Link
                href="/alerts/manage"
                className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline"
              >
                Manage all
                <ArrowRight className="h-3.5 w-3.5" />
              </Link>
            </div>
          )}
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
        ) : recentAlerts.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <Bell className="h-5 w-5 text-slate-400" />
            <p className="mt-2 text-sm font-medium text-slate-700">
              No alerts recorded yet
            </p>
            <p className="mt-1 text-sm text-slate-500">
              Operational alerts will appear here as soon as they are raised.
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[760px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Alert Code</th>
                  <th className="py-2 pr-4 font-medium">Title</th>
                  <th className="py-2 pr-4 font-medium">Category</th>
                  <th className="py-2 pr-4 font-medium">Severity</th>
                  <th className="py-2 pr-4 font-medium">Status</th>
                  <th className="py-2 text-right font-medium">Created</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {recentAlerts.map((alert) => (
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
                        className="text-slate-900 hover:text-blue-600"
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
                    <td className="whitespace-nowrap py-3 text-right text-slate-500">
                      {formatDateTime(alert.createdAt)}
                    </td>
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
