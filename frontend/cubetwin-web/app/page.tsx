import { AlertTriangle, Gauge, Package, Truck, type LucideIcon } from "lucide-react";
import ParcelTrendsChart from "@/components/dashboard/ParcelTrendsChart";
import RecentActivityList from "@/components/dashboard/RecentActivityList";

type Kpi = {
  title: string;
  value: string;
  note: string;
  icon: LucideIcon;
};

// Illustrative sample values only, not real operational measurements.
const kpis: Kpi[] = [
  {
    title: "Total Parcels Today",
    value: "1,284",
    note: "+12.4% vs yesterday",
    icon: Package,
  },
  {
    title: "Active Trucks",
    value: "18 / 24",
    note: "6 currently loading at bays",
    icon: Truck,
  },
  {
    title: "Average Space Utilization",
    value: "84.6%",
    note: "Target threshold: 85%",
    icon: Gauge,
  },
  {
    title: "Operational Alerts",
    value: "3",
    note: "2 damage flags, 1 weight warning",
    icon: AlertTriangle,
  },
];

export default function Home() {
  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section>
        <h1 className="text-xl font-semibold text-slate-900">
          Operations Overview
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          A simulated snapshot of parcel flow, fleet capacity, and hub
          operations.
        </p>
      </section>

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {kpis.map(({ title, value, note, icon: Icon }) => (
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
              {value}
            </p>
            <p className="mt-1 text-sm text-slate-500">{note}</p>
          </div>
        ))}
      </section>

      <section className="grid grid-cols-1 gap-4 lg:grid-cols-3">
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm lg:col-span-2">
          <h2 className="mb-4 text-base font-semibold text-slate-900">
            Parcel Processing Trends
          </h2>
          <ParcelTrendsChart />
        </div>
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
          <h2 className="mb-4 text-base font-semibold text-slate-900">
            Recent Hub Activities & Alerts
          </h2>
          <RecentActivityList />
        </div>
      </section>
    </div>
  );
}
