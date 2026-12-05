import { X } from "lucide-react";
import type { Parcel } from "@/lib/types/parcel";
import { formatDimensionsM } from "@/lib/utils/units";
import StatusBadge from "./StatusBadge";

export default function ParcelDetails({
  parcel,
  onClose,
}: {
  parcel: Parcel;
  onClose: () => void;
}) {
  const rows: { label: string; value: React.ReactNode }[] = [
    { label: "Destination", value: parcel.destination },
    {
      label: "Dimensions",
      value: formatDimensionsM(parcel.lengthM, parcel.widthM, parcel.heightM),
    },
    { label: "Weight", value: `${parcel.weightKg} kg` },
    { label: "Delivery sequence", value: parcel.deliverySequence },
    { label: "Fragile", value: parcel.fragile ? "Yes" : "No" },
    { label: "Status", value: <StatusBadge status={parcel.status} /> },
    { label: "Truck", value: parcel.truckId ?? "Unassigned" },
  ];

  return (
    <div className="fixed inset-0 z-50 flex justify-end">
      <div className="absolute inset-0 bg-slate-900/50" onClick={onClose} aria-hidden="true" />
      <aside
        role="dialog"
        aria-modal="true"
        aria-label="Parcel details"
        className="relative h-full w-full max-w-sm overflow-y-auto bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-start justify-between">
          <div>
            <p className="text-xs text-slate-500">Parcel details</p>
            <h2 className="text-lg font-semibold text-slate-900">
              {parcel.trackingNumber}
            </h2>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close details"
          >
            <X className="h-5 w-5" />
          </button>
        </div>
        <dl className="divide-y divide-slate-100">
          {rows.map(({ label, value }) => (
            <div key={label} className="flex items-center justify-between gap-4 py-3 text-sm">
              <dt className="text-slate-500">{label}</dt>
              <dd className="text-right font-medium text-slate-900">{value}</dd>
            </div>
          ))}
        </dl>
        <p className="mt-4 text-xs text-slate-500">Simulated sample data.</p>
      </aside>
    </div>
  );
}
