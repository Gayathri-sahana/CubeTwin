import type { ParcelStatus } from "@/lib/types/parcel";

const styles: Record<ParcelStatus, string> = {
  Received: "bg-slate-100 text-slate-700",
  Sorted: "bg-indigo-50 text-indigo-700",
  Loading: "bg-blue-50 text-blue-700",
  Loaded: "bg-emerald-50 text-emerald-700",
  Delivered: "bg-teal-50 text-teal-700",
  Exception: "bg-red-50 text-red-700",
};

export default function StatusBadge({ status }: { status: ParcelStatus }) {
  return (
    <span
      className={`inline-block rounded-full px-2 py-0.5 text-xs font-medium ${styles[status]}`}
    >
      {status}
    </span>
  );
}
