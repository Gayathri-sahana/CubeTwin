import {
  alertStatusLabels,
  type AlertSeverity,
  type AlertStatus,
} from "@/lib/types/alert";

const severityStyles: Record<AlertSeverity, string> = {
  Critical: "bg-red-50 text-red-700",
  High: "bg-orange-50 text-orange-700",
  Medium: "bg-amber-50 text-amber-700",
  Low: "bg-slate-100 text-slate-700",
};

const statusStyles: Record<AlertStatus, string> = {
  New: "bg-blue-50 text-blue-700",
  Acknowledged: "bg-indigo-50 text-indigo-700",
  Assigned: "bg-amber-50 text-amber-700",
  InProgress: "bg-sky-50 text-sky-700",
  Resolved: "bg-emerald-50 text-emerald-700",
  Dismissed: "bg-slate-100 text-slate-500",
};

export function AlertSeverityBadge({ severity }: { severity: AlertSeverity }) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${severityStyles[severity]}`}
    >
      {severity}
    </span>
  );
}

export function AlertStatusBadge({ status }: { status: AlertStatus }) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${statusStyles[status]}`}
    >
      {alertStatusLabels[status]}
    </span>
  );
}
