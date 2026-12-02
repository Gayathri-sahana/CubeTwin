import {
  AlertTriangle,
  CheckCircle2,
  PackageCheck,
  Route,
  Scale,
  Truck,
  type LucideIcon,
} from "lucide-react";

type ActivityStatus = "Completed" | "In Progress" | "Attention" | "Warning";

type Activity = {
  title: string;
  description: string;
  time: string;
  status: ActivityStatus;
  icon: LucideIcon;
};

// Illustrative simulated events, not live operational data.
const activities: Activity[] = [
  {
    title: "Parcel batch received",
    description: "126 parcels received at inbound hub",
    time: "12:15 PM",
    status: "Completed",
    icon: PackageCheck,
  },
  {
    title: "Loading operation started",
    description: "Truck TRK-104 loading at Bay 03",
    time: "12:08 PM",
    status: "In Progress",
    icon: Truck,
  },
  {
    title: "Damage inspection flagged",
    description: "2 parcels require inspection",
    time: "11:52 AM",
    status: "Attention",
    icon: AlertTriangle,
  },
  {
    title: "Weight warning detected",
    description: "Truck TRK-108 approaching its simulated weight limit",
    time: "11:40 AM",
    status: "Warning",
    icon: Scale,
  },
  {
    title: "Route sorting completed",
    description: "84 parcels sorted by delivery sequence",
    time: "11:25 AM",
    status: "Completed",
    icon: Route,
  },
];

const statusStyles: Record<ActivityStatus, string> = {
  Completed: "bg-emerald-50 text-emerald-700",
  "In Progress": "bg-blue-50 text-blue-700",
  Attention: "bg-amber-50 text-amber-700",
  Warning: "bg-red-50 text-red-700",
};

export default function RecentActivityList() {
  return (
    <div>
      <p className="-mt-2 mb-3 flex items-center gap-1.5 text-xs text-slate-500">
        <CheckCircle2 className="h-3.5 w-3.5" />
        Simulated sample events
      </p>
      <ul className="divide-y divide-slate-100">
        {activities.map(({ title, description, time, status, icon: Icon }) => (
          <li key={title} className="flex gap-3 py-3 first:pt-0 last:pb-0">
            <div className="mt-0.5 h-8 w-8 shrink-0 rounded-lg bg-slate-100 p-1.5 text-slate-600">
              <Icon className="h-5 w-5" />
            </div>
            <div className="min-w-0 flex-1">
              <div className="flex items-start justify-between gap-2">
                <p className="text-sm font-medium text-slate-900">{title}</p>
                <span className="shrink-0 text-xs text-slate-500">{time}</span>
              </div>
              <p className="mt-0.5 text-sm text-slate-500">{description}</p>
              <span
                className={`mt-1.5 inline-block rounded-full px-2 py-0.5 text-xs font-medium ${statusStyles[status]}`}
              >
                {status}
              </span>
            </div>
          </li>
        ))}
      </ul>
    </div>
  );
}
