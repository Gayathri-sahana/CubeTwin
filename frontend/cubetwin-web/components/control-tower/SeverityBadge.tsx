import type { ControlTowerSeverity } from "@/lib/types/control-tower";

const severityStyles: Record<ControlTowerSeverity, string> = {
  Critical: "border-red-200 bg-red-50 text-red-700",
  High: "border-orange-200 bg-orange-50 text-orange-700",
  Warning: "border-amber-200 bg-amber-50 text-amber-800",
  Info: "border-blue-200 bg-blue-50 text-blue-700",
};

const severityDots: Record<ControlTowerSeverity, string> = {
  Critical: "bg-red-500",
  High: "bg-orange-500",
  Warning: "bg-amber-500",
  Info: "bg-blue-500",
};

export function SeverityBadge({ severity }: { severity: ControlTowerSeverity }) {
  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs font-medium ${severityStyles[severity]}`}
    >
      <span className={`h-1.5 w-1.5 rounded-full ${severityDots[severity]}`} />
      {severity}
    </span>
  );
}

export function HealthStatusBadge({ status }: { status: string }) {
  const normalized = status.toLowerCase();
  const style =
    normalized === "healthy"
      ? "border-emerald-200 bg-emerald-50 text-emerald-800"
      : normalized === "critical"
        ? "border-red-200 bg-red-50 text-red-800"
        : "border-amber-200 bg-amber-50 text-amber-800";

  const dot =
    normalized === "healthy"
      ? "bg-emerald-500"
      : normalized === "critical"
        ? "bg-red-500"
        : "bg-amber-500";

  const label =
    status === "AttentionRequired" ? "Attention Required" : status;

  return (
    <span
      className={`inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-semibold ${style}`}
    >
      <span className={`h-2 w-2 rounded-full ${dot}`} />
      {label}
    </span>
  );
}

const entityTypeStyles: Record<string, string> = {
  Route: "border-indigo-200 bg-indigo-50 text-indigo-700",
  Alert: "border-rose-200 bg-rose-50 text-rose-700",
  Truck: "border-sky-200 bg-sky-50 text-sky-700",
  LoadingPlan: "border-violet-200 bg-violet-50 text-violet-700",
  Parcel: "border-slate-200 bg-slate-100 text-slate-700",
};

export function EntityTypeBadge({ entityType }: { entityType: string }) {
  const style =
    entityTypeStyles[entityType] ??
    "border-slate-200 bg-slate-100 text-slate-700";
  const label = entityType === "LoadingPlan" ? "Loading Plan" : entityType;
  return (
    <span
      className={`inline-flex items-center rounded border px-1.5 py-0.5 text-[11px] font-medium ${style}`}
    >
      {label}
    </span>
  );
}
