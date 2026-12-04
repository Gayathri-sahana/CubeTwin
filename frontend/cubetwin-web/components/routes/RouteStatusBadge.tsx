import {
  routeStatusLabels,
  routeStopStatusLabels,
  type RouteStatus,
  type RouteStopStatus,
} from "@/lib/types/route";

const routeStyles: Record<RouteStatus, string> = {
  Planned: "bg-slate-100 text-slate-700",
  InProgress: "bg-blue-50 text-blue-700",
  Completed: "bg-emerald-50 text-emerald-700",
  Cancelled: "bg-red-50 text-red-700",
};

const stopStyles: Record<RouteStopStatus, string> = {
  Pending: "bg-slate-100 text-slate-700",
  Arrived: "bg-amber-50 text-amber-700",
  Completed: "bg-emerald-50 text-emerald-700",
  Skipped: "bg-slate-100 text-slate-500",
};

export function RouteStatusBadge({ status }: { status: RouteStatus }) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${routeStyles[status]}`}
    >
      {routeStatusLabels[status]}
    </span>
  );
}

export function RouteStopStatusBadge({ status }: { status: RouteStopStatus }) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${stopStyles[status]}`}
    >
      {routeStopStatusLabels[status]}
    </span>
  );
}
