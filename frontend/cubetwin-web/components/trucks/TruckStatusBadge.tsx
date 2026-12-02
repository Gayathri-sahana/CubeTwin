import { truckStatusLabels, type TruckStatus } from "@/lib/types/truck";

const styles: Record<TruckStatus, string> = {
  Available: "bg-emerald-50 text-emerald-700",
  InUse: "bg-blue-50 text-blue-700",
  Maintenance: "bg-amber-50 text-amber-700",
};

export default function TruckStatusBadge({ status }: { status: TruckStatus }) {
  return (
    <span
      className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${styles[status]}`}
    >
      {truckStatusLabels[status]}
    </span>
  );
}
