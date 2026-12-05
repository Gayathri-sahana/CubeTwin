"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import {
  AlertTriangle,
  Boxes,
  Loader2,
  Package,
  Truck,
} from "lucide-react";
import ParcelTrendsChart from "@/components/dashboard/ParcelTrendsChart";
import RecentActivityList from "@/components/dashboard/RecentActivityList";
import { getControlTowerOverview } from "@/lib/api/control-tower";
import { getConveyorVisionDashboard } from "@/lib/api/conveyor-vision";
import { getParcels } from "@/lib/api/parcels";
import { getTrucks } from "@/lib/api/trucks";

type LiveKpis = {
  totalParcels: number;
  unassignedParcels: number;
  totalTrucks: number;
  availableTrucks: number;
  loadPlannerReady: number;
  verifiedParcels: number;
  totalExceptions: number;
  healthStatus: string;
};

export default function Home() {
  const [kpis, setKpis] = useState<LiveKpis | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      getParcels(),
      getTrucks(),
      getConveyorVisionDashboard(),
      getControlTowerOverview(),
    ])
      .then(([parcels, trucks, cvDash, ctOverview]) => {
        if (cancelled) return;
        setKpis({
          totalParcels: parcels.length,
          unassignedParcels: parcels.filter((p) => p.truckId === null).length,
          totalTrucks: trucks.length,
          availableTrucks: trucks.filter((t) => t.status === "Available")
            .length,
          loadPlannerReady: cvDash.loadPlannerReadyCount,
          verifiedParcels: cvDash.verifiedParcels,
          totalExceptions: ctOverview.totalExceptions,
          healthStatus: ctOverview.overallHealthStatus,
        });
        setError("");
      })
      .catch((err) => {
        if (!cancelled) {
          setError(
            err instanceof Error
              ? err.message
              : "Could not load live operational KPIs from the backend.",
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  const cards = kpis
    ? [
        {
          title: "Total Parcels",
          value: String(kpis.totalParcels),
          note: `${kpis.unassignedParcels} unassigned · Live Supabase`,
          icon: Package,
          href: "/parcels",
        },
        {
          title: "Fleet Trucks",
          value: `${kpis.availableTrucks} / ${kpis.totalTrucks}`,
          note: `${kpis.availableTrucks} available · Live Supabase`,
          icon: Truck,
          href: "/trucks",
        },
        {
          title: "Load-Planner Ready",
          value: String(kpis.loadPlannerReady),
          note: `${kpis.verifiedParcels} AI/vision verified · Live DB`,
          icon: Boxes,
          href: "/load-planner",
        },
        {
          title: "Control Tower Alerts",
          value: String(kpis.totalExceptions),
          note: `Status: ${kpis.healthStatus} · Live Analysis`,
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
          className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          {error}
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
            <span className="rounded-full border border-amber-200 bg-amber-50 px-2.5 py-0.5 text-[11px] font-medium text-amber-800">
              Demo Data
            </span>
          </div>
          <ParcelTrendsChart />
        </div>
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
          <div className="mb-4 flex items-center justify-between gap-2">
            <h2 className="text-base font-semibold text-slate-900">
              Recent Hub Activities &amp; Alerts
            </h2>
            <span className="rounded-full border border-amber-200 bg-amber-50 px-2.5 py-0.5 text-[11px] font-medium text-amber-800">
              Demo Data
            </span>
          </div>
          <RecentActivityList />
        </div>
      </section>
    </div>
  );
}
