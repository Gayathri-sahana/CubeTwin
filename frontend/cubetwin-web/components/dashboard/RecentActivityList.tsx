"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import {
  AlertCircle,
  AlertTriangle,
  Bell,
  CheckCircle2,
  Loader2,
  RefreshCw,
} from "lucide-react";
import { getAlerts } from "@/lib/api/alerts";
import type { AlertSeverity, AlertSummaryItem } from "@/lib/types/alert";
import { formatAlertActivitySubtitle } from "@/lib/utils/dashboard-overview";

const severityBadgeStyles: Record<AlertSeverity, string> = {
  Critical: "bg-red-50 text-red-700",
  High: "bg-amber-50 text-amber-800",
  Medium: "bg-blue-50 text-blue-700",
  Low: "bg-slate-100 text-slate-600",
};

function formatEventTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
}

export default function RecentActivityList() {
  const [alerts, setAlerts] = useState<AlertSummaryItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [reloadNonce, setReloadNonce] = useState(0);

  useEffect(() => {
    let active = true;
    getAlerts({ page: 1, pageSize: 5 })
      .then((res) => {
        if (!active) return;
        setAlerts(res.items);
        setError("");
      })
      .catch((err) => {
        if (!active) return;
        setError(
          err instanceof Error ? err.message : "Could not load recent hub alerts.",
        );
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [reloadNonce]);

  function handleRetry() {
    setLoading(true);
    setError("");
    setReloadNonce((n) => n + 1);
  }

  if (loading) {
    return (
      <div className="flex h-64 items-center justify-center gap-2 text-sm text-slate-500">
        <Loader2 className="h-5 w-5 animate-spin text-blue-600" />
        Loading recent hub alerts...
      </div>
    );
  }

  if (error) {
    return (
      <div
        role="alert"
        className="flex h-64 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-4 text-center"
      >
        <AlertCircle className="h-6 w-6 text-red-500" />
        <p className="mt-2 text-sm font-medium text-red-800">
          Could not load recent alerts
        </p>
        <p className="mt-1 text-xs text-red-700">{error}</p>
        <button
          type="button"
          onClick={handleRetry}
          className="mt-3 inline-flex items-center gap-1.5 rounded-md border border-red-300 bg-white px-3 py-1.5 text-xs font-medium text-red-700 hover:bg-red-100"
        >
          <RefreshCw className="h-3.5 w-3.5" />
          Retry
        </button>
      </div>
    );
  }

  if (alerts.length === 0) {
    return (
      <div className="flex h-64 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-4 text-center">
        <Bell className="h-6 w-6 text-slate-400" />
        <p className="mt-2 text-sm font-medium text-slate-700">
          No recent hub alerts or activities
        </p>
        <p className="mt-1 text-xs text-slate-500">
          Operational alerts and events from Supabase will appear here.
        </p>
      </div>
    );
  }

  return (
    <div>
      <p className="-mt-2 mb-3 flex items-center gap-1.5 text-xs text-slate-500">
        <CheckCircle2 className="h-3.5 w-3.5 text-emerald-600" />
        Live operational alerts from Supabase
      </p>
      <ul className="divide-y divide-slate-100">
        {alerts.map((alert) => {
          const isResolved =
            alert.status === "Resolved" || alert.status === "Dismissed";
          return (
            <li key={alert.id} className="flex gap-3 py-3 first:pt-0 last:pb-0">
              <div className="mt-0.5 h-8 w-8 shrink-0 rounded-lg bg-slate-100 p-1.5 text-slate-600">
                {isResolved ? (
                  <CheckCircle2 className="h-5 w-5 text-emerald-600" />
                ) : (
                  <AlertTriangle className="h-5 w-5 text-amber-600" />
                )}
              </div>
              <div className="min-w-0 flex-1">
                <div className="flex items-start justify-between gap-2">
                  <Link
                    href={`/alerts/${alert.id}`}
                    className="truncate text-sm font-medium text-slate-900 hover:text-blue-600 hover:underline"
                  >
                    {alert.title}
                  </Link>
                  <span className="shrink-0 text-xs text-slate-500">
                    {formatEventTime(alert.createdAt)}
                  </span>
                </div>
                <p className="mt-0.5 line-clamp-2 text-xs text-slate-500">
                  {formatAlertActivitySubtitle(alert)}
                </p>
                <div className="mt-1.5 flex flex-wrap gap-1.5">
                  <span
                    className={`inline-block rounded-full px-2 py-0.5 text-[11px] font-medium ${severityBadgeStyles[alert.severity]}`}
                  >
                    {alert.severity}
                  </span>
                  <span className="inline-block rounded-full bg-slate-100 px-2 py-0.5 text-[11px] font-medium text-slate-600">
                    {alert.status}
                  </span>
                </div>
              </div>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
