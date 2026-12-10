"use client";

import { useEffect, useState } from "react";
import { AlertCircle, Loader2, RefreshCw } from "lucide-react";
import {
  Area,
  AreaChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { getParcelAnalytics } from "@/lib/api/reports";
import {
  mapDailyTrendsForChart,
  summarizeTrendCounts,
  type DashboardTrendPoint,
} from "@/lib/utils/dashboard-overview";

export default function ParcelTrendsChart() {
  const [points, setPoints] = useState<DashboardTrendPoint[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [reloadNonce, setReloadNonce] = useState(0);

  useEffect(() => {
    let active = true;
    getParcelAnalytics()
      .then((res) => {
        if (!active) return;
        setPoints(mapDailyTrendsForChart(res.dailyIntakeTrends));
        setError("");
      })
      .catch((err) => {
        if (!active) return;
        setError(
          err instanceof Error ? err.message : "Could not load parcel trends.",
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
        Loading daily parcel trends...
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
          Could not load parcel trends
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

  if (points.length === 0) {
    return (
      <div className="flex h-64 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-4 text-center">
        <p className="text-sm font-medium text-slate-700">
          No parcel intake trend data recorded yet
        </p>
        <p className="mt-1 text-xs text-slate-500">
          Daily parcel intake and delivery trends will appear here once parcels are registered.
        </p>
      </div>
    );
  }

  const { totalIntake, totalDelivered } = summarizeTrendCounts(points);

  return (
    <div>
      <p className="-mt-2 mb-4 text-xs text-slate-500">
        Live daily parcel intake from Supabase · {totalIntake} registered · {totalDelivered} delivered across {points.length} day{points.length === 1 ? "" : "s"}
      </p>
      <div className="h-64 w-full">
        <ResponsiveContainer width="100%" height="100%">
          <AreaChart
            data={points}
            margin={{ top: 8, right: 8, left: -16, bottom: 0 }}
          >
            <defs>
              <linearGradient id="parcelFill" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#2563eb" stopOpacity={0.2} />
                <stop offset="100%" stopColor="#2563eb" stopOpacity={0} />
              </linearGradient>
            </defs>
            <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" vertical={false} />
            <XAxis
              dataKey="label"
              tick={{ fontSize: 12, fill: "#64748b" }}
              tickLine={false}
              axisLine={{ stroke: "#e2e8f0" }}
              interval="preserveStartEnd"
              minTickGap={8}
            />
            <YAxis
              tick={{ fontSize: 12, fill: "#64748b" }}
              tickLine={false}
              axisLine={false}
              allowDecimals={false}
            />
            <Tooltip
              formatter={(value, name) => [
                `${value} parcels`,
                name === "intakeCount" ? "Intake" : "Delivered",
              ]}
              labelFormatter={(label) => `Date: ${label}`}
              contentStyle={{
                borderRadius: 8,
                border: "1px solid #e2e8f0",
                fontSize: 12,
              }}
            />
            <Area
              type="monotone"
              dataKey="intakeCount"
              stroke="#2563eb"
              strokeWidth={2}
              fill="url(#parcelFill)"
            />
          </AreaChart>
        </ResponsiveContainer>
      </div>
    </div>
  );
}
