import type {
  MeasurementStatus,
  RegistrationMethod,
} from "@/lib/types/conveyor-vision";

const measurementStyles: Record<MeasurementStatus, string> = {
  PENDING: "border-slate-200 bg-slate-100 text-slate-700",
  ESTIMATED: "border-amber-200 bg-amber-50 text-amber-800",
  VERIFIED: "border-emerald-200 bg-emerald-50 text-emerald-800",
  MANUAL: "border-blue-200 bg-blue-50 text-blue-800",
};

const methodStyles: Record<RegistrationMethod, string> = {
  MANUAL: "border-slate-200 bg-slate-50 text-slate-700",
  IMAGE: "border-indigo-200 bg-indigo-50 text-indigo-700",
};

export function MeasurementStatusBadge({
  status,
}: {
  status: MeasurementStatus;
}) {
  return (
    <span
      className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium ${measurementStyles[status]}`}
    >
      {status}
    </span>
  );
}

export function RegistrationMethodBadge({
  method,
  aiDetected = false,
}: {
  method: RegistrationMethod;
  aiDetected?: boolean;
}) {
  const label =
    method === "IMAGE"
      ? aiDetected
        ? "Image AI"
        : "Image (Manual)"
      : "Manual";

  return (
    <span
      className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium ${methodStyles[method]}`}
    >
      {label}
    </span>
  );
}
