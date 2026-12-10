"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import {
  AlertTriangle,
  Boxes,
  Loader2,
  Package,
  RefreshCw,
  Truck,
} from "lucide-react";
import ParcelTrendsChart from "@/components/dashboard/ParcelTrendsChart";
import RecentActivityList from "@/components/dashboard/RecentActivityList";
import { getControlTowerOverview } from "@/lib/api/control-tower";
import { getConveyorVisionDashboard } from "@/lib/api/conveyor-vision";
import { getParcels } from "@/lib/api/parcels";
import { getTrucks } from "@/lib/api/trucks";

type LiveKpis = {
  totalParcels: number | null;
  unassignedParcels: number | null;
  totalTrucks: number | null;
  availableTrucks: number | null;
  loadPlannerReady: number | null;
  verifiedParcels: number | null;
  totalExceptions: number | null;
  healthStatus: string | null;
};

export default function Home() {
  const [kpis, setKpis] = useState<LiveKpis | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  const loadKpis = useCallback(async () => {
    const [parcelsRes, trucksRes, cvRes, ctRes] = await Promise.allSettled([
      getParcels(),
      getTrucks(),
      getConveyorVisionDashboard(),
      getControlTowerOverview(),
    ]);

    const failures: string[] = [];
    if (parcelsRes.status === "rejected") failures.push("Parcels");
    if (trucksRes.status === "rejected") failures.push("Trucks");
    if (cvRes.status === "rejected") failures.push("Conveyor Vision");
    if (ctRes.status === "rejected") failures.push("Control Tower");

    const anySucceeded = failures.length < 4;
    if (anySucceeded) {
      setKpis({
        totalParcels:
          parcelsRes.status === "fulfilled" ? parcelsRes.value.length : null,
        unassignedParcels:
          parcelsRes.status === "fulfilled"
            ? parcelsRes.value.filter((p) => p.truckId === null).length
            : null,
        totalTrucks:
          trucksRes.status === "fulfilled" ? trucksRes.value.length : null,
        availableTrucks:
          trucksRes.status === "fulfilled"
            ? trucksRes.value.filter((t) => t.status === "Available").length
            : null,
        loadPlannerReady:
          cvRes.status === "fulfilled"
            ? cvRes.value.loadPlannerReadyCount
            : null,
        verifiedParcels:
          cvRes.status === "fulfilled" ? cvRes.value.verifiedParcels : null,
        totalExceptions:
          ctRes.status === "fulfilled" ? ctRes.value.totalExceptions : null,
        healthStatus:
          ctRes.status === "fulfilled" ? ctRes.value.overallHealthStatus : null,
      });
    } else {
      setKpis(null);
    }

    if (failures.length > 0) {
      setError(
        failures.length === 4
          ? "Could not load live operational KPIs from the backend."
          : `Some live KPI sources could not be loaded: ${failures.join(", ")}.`,
      );
    } else {
      setError("");
    }

    setLoading(false);
  }, []);

  function handleRetryKpis() {
    setLoading(true);
    setError("");
    void loadKpis();
  }

  useEffect(() => {
    let cancelled = false;
    Promise.allSettled([
      getParcels(),
      getTrucks(),
      getConveyorVisionDashboard(),
      getControlTowerOverview(),
    ]).then(([parcelsRes, trucksRes, cvRes, ctRes]) => {
      if (cancelled) return;
      const failures: string[] = [];
      if (parcelsRes.status === "rejected") failures.push("Parcels");
      if (trucksRes.status === "rejected") failures.push("Trucks");
      if (cvRes.status === "rejected") failures.push("Conveyor Vision");
      if (ctRes.status === "rejected") failures.push("Control Tower");

      if (failures.length < 4) {
        setKpis({
          totalParcels:
            parcelsRes.status === "fulfilled" ? parcelsRes.value.length : null,
          unassignedParcels:
            parcelsRes.status === "fulfilled"
              ? parcelsRes.value.filter((p) => p.truckId === null).length
              : null,
          totalTrucks:
            trucksRes.status === "fulfilled" ? trucksRes.value.length : null,
          availableTrucks:
            trucksRes.status === "fulfilled"
              ? trucksRes.value.filter((t) => t.status === "Available").length
              : null,
          loadPlannerReady:
            cvRes.status === "fulfilled"
              ? cvRes.value.loadPlannerReadyCount
              : null,
          verifiedParcels:
            cvRes.status === "fulfilled" ? cvRes.value.verifiedParcels : null,
          totalExceptions:
            ctRes.status === "fulfilled" ? ctRes.value.totalExceptions : null,
          healthStatus:
            ctRes.status === "fulfilled"
              ? ctRes.value.overallHealthStatus
              : null,
        });
      } else {
        setKpis(null);
      }

      if (failures.length > 0) {
        setError(
          failures.length === 4
            ? "Could not load live operational KPIs from the backend."
            : `Some live KPI sources could not be loaded: ${failures.join(", ")}.`,
        );
      } else {
        setError("");
      }
      setLoading(false);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  const cards = kpis
    ? [
        {
          title: "Total Parcels",
          value: kpis.totalParcels !== null ? String(kpis.totalParcels) : "—",
          note:
            kpis.unassignedParcels !== null
              ? `${kpis.unassignedParcels} unassigned · Live Supabase`
              : "Unavailable",
          icon: Package,
          href: "/parcels",
        },
        {
          title: "Fleet Trucks",
          value:
            kpis.availableTrucks !== null && kpis.totalTrucks !== null
              ? `${kpis.availableTrucks} / ${kpis.totalTrucks}`
              : "—",
          note:
            kpis.availableTrucks !== null
              ? `${kpis.availableTrucks} available · Live Supabase`
              : "Unavailable",
          icon: Truck,
          href: "/trucks",
        },
        {
          title: "Load-Planner Ready",
          value:
            kpis.loadPlannerReady !== null
              ? String(kpis.loadPlannerReady)
              : "—",
          note:
            kpis.verifiedParcels !== null
              ? `${kpis.verifiedParcels} AI/vision verified · Live DB`
              : "Unavailable",
          icon: Boxes,
          href: "/load-planner",
        },
        {
          title: "Control Tower Exceptions",
          value:
            kpis.totalExceptions !== null ? String(kpis.totalExceptions) : "—",
          note:
            kpis.healthStatus !== null
              ? `Status: ${kpis.healthStatus} · Live Analysis`
              : "Unavailable",
          icon: AlertTriangle,
          href: "/control-tower",
        },
      ]
    : [];

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section>
        <h1 className="text-xl font-semibold text-slate-900">
          Operations Overview
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          Live parcel, fleet, load-planning, and Control Tower KPIs from
          Supabase PostgreSQL.
        </p>
      </section>

      {error && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          <span>{error}</span>
          <button
            type="button"
            onClick={handleRetryKpis}
            disabled={loading}
            className="inline-flex shrink-0 items-center gap-1.5 rounded-md border border-red-300 bg-white px-3 py-1 text-xs font-medium text-red-700 hover:bg-red-100 disabled:opacity-60"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${loading ? "animate-spin" : ""}`} />
            Retry
          </button>
        </div>
      )}

      {loading ? (
        <div className="flex h-32 items-center justify-center rounded-xl border border-slate-200 bg-white text-sm text-slate-500 shadow-sm">
          <Loader2 className="mr-2 h-5 w-5 animate-spin text-blue-600" />
          Loading live operational KPIs...
        </div>
      ) : (
        <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {cards.map(({ title, value, note, icon: Icon, href }) => (
            <Link
              key={title}
              href={href}
              className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm transition-colors hover:border-blue-300"
            >
              <div className="flex items-start justify-between">
                <p className="text-sm font-medium text-slate-500">{title}</p>
                <div className="rounded-lg bg-blue-50 p-2 text-blue-600">
                  <Icon className="h-5 w-5" />
                </div>
              </div>
              <p className="mt-3 text-2xl font-semibold text-slate-900">
                {value}
              </p>
              <p className="mt-1 text-xs text-slate-500">{note}</p>
            </Link>
          ))}
        </section>
      )}

      <section className="grid grid-cols-1 gap-4 lg:grid-cols-3">
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm lg:col-span-2">
          <div className="mb-4 flex items-center justify-between gap-2">
            <h2 className="text-base font-semibold text-slate-900">
              Parcel Processing Trends
            </h2>
            <Link
              href="/reports"
              className="text-xs font-medium text-blue-600 hover:underline"
            >
              View full analytics
            </Link>
          </div>
          <ParcelTrendsChart />
        </div>
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
          <div className="mb-4 flex items-center justify-between gap-2">
            <h2 className="text-base font-semibold text-slate-900">
              Recent Hub Activities &amp; Alerts
            </h2>
            <Link
              href="/alerts"
              className="text-xs font-medium text-blue-600 hover:underline"
            >
              View all alerts
            </Link>
          </div>
          <RecentActivityList />
        </div>
      </section>
    </div>
  );
}
