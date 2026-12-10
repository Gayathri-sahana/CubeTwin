"use client";

import { useEffect, useState, type ReactNode } from "react";
import { AlertCircle, Loader2, Package, X } from "lucide-react";
import { getParcels } from "@/lib/api/parcels";
import type { Parcel } from "@/lib/types/parcel";
import type { Truck } from "@/lib/types/truck";
import { formatDimensionsM } from "@/lib/utils/units";
import StatusBadge from "@/components/parcels/StatusBadge";
import TruckCapacityBar from "@/components/trucks/TruckCapacityBar";
import TruckStatusBadge from "@/components/trucks/TruckStatusBadge";

function kg(value: number) {
  return `${value.toLocaleString()} kg`;
}

export default function TruckDetails({
  truck,
  onClose,
}: {
  truck: Truck;
  onClose: () => void;
}) {
  const [parcels, setParcels] = useState<Parcel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");

  useEffect(() => {
    let cancelled = false;
    getParcels()
      .then((data) => {
        if (!cancelled) {
          setParcels(data);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(
            error instanceof Error
              ? error.message
              : "Could not load assigned parcels.",
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [truck.id]);

  async function retryLoad() {
    setLoading(true);
    setLoadError("");
    try {
      setParcels(await getParcels());
    } catch (error) {
      setLoadError(
        error instanceof Error
          ? error.message
          : "Could not load assigned parcels.",
      );
    } finally {
      setLoading(false);
    }
  }

  const assignedParcels = parcels.filter(
    (p) =>
      p.truckId !== null &&
      p.truckId.toLowerCase() === truck.truckCode.toLowerCase(),
  );
  const activeParcels = assignedParcels.filter((p) => p.status !== "Delivered");
  const deliveredParcels = assignedParcels.filter(
    (p) => p.status === "Delivered",
  );

  const rows: { label: string; value: ReactNode }[] = [
    { label: "Truck code", value: truck.truckCode },
    { label: "Registration number", value: truck.registrationNumber },
    { label: "Truck type", value: truck.truckType },
    { label: "Status", value: <TruckStatusBadge status={truck.status} /> },
    {
      label: "Dimensions",
      value: formatDimensionsM(truck.lengthM, truck.widthM, truck.heightM),
    },
    { label: "Maximum weight capacity", value: kg(truck.maxWeightCapacityKg) },
    { label: "Active assigned weight", value: kg(truck.assignedWeight) },
    { label: "Remaining capacity", value: kg(truck.remainingWeight) },
    { label: "Active parcels", value: truck.parcelCount },
  ];

  return (
    <div className="fixed inset-0 z-50 flex justify-end">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={onClose}
        aria-hidden="true"
      />
      <aside
        role="dialog"
        aria-modal="true"
        aria-label="Truck details"
        className="relative h-full w-full max-w-xl overflow-y-auto bg-white p-6 shadow-xl"
      >
        <div className="mb-5 flex items-start justify-between gap-4">
          <div>
            <p className="text-xs text-slate-500">Truck details</p>
            <div className="mt-0.5 flex items-center gap-2.5">
              <h2 className="text-lg font-semibold text-slate-900">
                {truck.truckCode}
              </h2>
              <TruckStatusBadge status={truck.status} />
            </div>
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

        <section className="mb-5 rounded-xl border border-slate-200 bg-slate-50/70 p-4">
          <h3 className="mb-2.5 text-xs font-semibold uppercase tracking-wide text-slate-500">
            Weight Capacity
          </h3>
          <TruckCapacityBar
            assignedWeight={truck.assignedWeight}
            maxWeightCapacity={truck.maxWeightCapacityKg}
            remainingWeight={truck.remainingWeight}
          />
        </section>

        <dl className="divide-y divide-slate-100 rounded-xl border border-slate-200 px-4">
          {rows.map(({ label, value }) => (
            <div
              key={label}
              className="flex items-center justify-between gap-4 py-3 text-sm"
            >
              <dt className="text-slate-500">{label}</dt>
              <dd className="text-right font-medium text-slate-900">{value}</dd>
            </div>
          ))}
        </dl>

        <section className="mt-6">
          <div className="mb-3 flex items-center justify-between">
            <h3 className="text-sm font-semibold text-slate-900">
              Active Load
            </h3>
            {!loading && !loadError && (
              <span className="text-xs text-slate-500">
                {activeParcels.length}{" "}
                {activeParcels.length === 1 ? "active parcel" : "active parcels"}
              </span>
            )}
          </div>

          {loading ? (
            <div className="flex min-h-32 items-center justify-center gap-2 rounded-lg border border-slate-200 text-sm text-slate-500">
              <Loader2 className="h-4 w-4 animate-spin" />
              Loading assigned parcels...
            </div>
          ) : loadError ? (
            <div
              role="alert"
              className="flex min-h-32 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-4 py-5 text-center"
            >
              <AlertCircle className="h-5 w-5 text-red-500" />
              <p className="mt-2 text-sm font-medium text-red-800">
                Could not load assigned parcels
              </p>
              <p className="mt-1 text-xs text-red-700">{loadError}</p>
              <button
                type="button"
                onClick={retryLoad}
                className="mt-3 rounded-lg border border-red-300 bg-white px-3 py-1.5 text-xs font-medium text-red-700 hover:bg-red-50"
              >
                Try again
              </button>
            </div>
          ) : activeParcels.length === 0 ? (
            <div className="flex min-h-32 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-4 py-6 text-center">
              <Package className="h-5 w-5 text-slate-400" />
              <p className="mt-2 text-sm font-medium text-slate-700">
                No active cargo assigned
              </p>
              <p className="mt-1 text-xs text-slate-500">
                This truck currently has no active (non-Delivered) parcels. Assign
                parcels from Parcel Management or 3D Load Planner.
              </p>
            </div>
          ) : (
            <div className="overflow-x-auto rounded-lg border border-slate-200">
              <table className="w-full min-w-[460px] text-left text-sm">
                <thead>
                  <tr className="border-b border-slate-200 bg-slate-50 text-xs uppercase text-slate-500">
                    <th className="px-3 py-2 font-medium">Tracking #</th>
                    <th className="px-3 py-2 font-medium">Destination</th>
                    <th className="px-3 py-2 font-medium">Weight</th>
                    <th className="px-3 py-2 font-medium">Seq.</th>
                    <th className="px-3 py-2 font-medium">Status</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {activeParcels.map((p) => (
                    <tr key={p.id} className="hover:bg-slate-50">
                      <td className="whitespace-nowrap px-3 py-2.5 font-medium text-slate-900">
                        {p.trackingNumber}
                      </td>
                      <td className="px-3 py-2.5 text-slate-700">
                        {p.destination}
                      </td>
                      <td className="whitespace-nowrap px-3 py-2.5 text-slate-700">
                        {p.weightKg} kg
                      </td>
                      <td className="px-3 py-2.5 text-slate-700">
                        {p.deliverySequence}
                      </td>
                      <td className="px-3 py-2.5">
                        <StatusBadge status={p.status} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>

        {!loading && !loadError && deliveredParcels.length > 0 && (
          <section className="mt-6">
            <div className="mb-3 flex items-center justify-between">
              <div>
                <h3 className="text-sm font-semibold text-slate-700">
                  Delivered History
                </h3>
                <p className="text-xs text-slate-500">
                  Historical deliveries retained for tracking · Excluded from active capacity
                </p>
              </div>
              <span className="text-xs text-slate-500">
                {deliveredParcels.length}{" "}
                {deliveredParcels.length === 1 ? "parcel" : "parcels"}
              </span>
            </div>

            <div className="overflow-x-auto rounded-lg border border-slate-200 bg-slate-50/50">
              <table className="w-full min-w-[460px] text-left text-sm">
                <thead>
                  <tr className="border-b border-slate-200 bg-slate-100/70 text-xs uppercase text-slate-500">
                    <th className="px-3 py-2 font-medium">Tracking #</th>
                    <th className="px-3 py-2 font-medium">Destination</th>
                    <th className="px-3 py-2 font-medium">Weight</th>
                    <th className="px-3 py-2 font-medium">Seq.</th>
                    <th className="px-3 py-2 font-medium">Status</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {deliveredParcels.map((p) => (
                    <tr key={p.id} className="text-slate-600 hover:bg-slate-100/50">
                      <td className="whitespace-nowrap px-3 py-2.5 font-medium text-slate-700">
                        {p.trackingNumber}
                      </td>
                      <td className="px-3 py-2.5">{p.destination}</td>
                      <td className="whitespace-nowrap px-3 py-2.5">
                        {p.weightKg} kg
                      </td>
                      <td className="px-3 py-2.5">{p.deliverySequence}</td>
                      <td className="px-3 py-2.5">
                        <StatusBadge status={p.status} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        )}
      </aside>
    </div>
  );
}
