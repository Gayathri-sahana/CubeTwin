import { AlertTriangle, CheckCircle2, Info } from "lucide-react";
import type { LoadPlan, LoadPlanItem } from "@/lib/types/load-plan";
import { formatDimensionsM } from "@/lib/utils/units";

type PlacementManifestProps = {
  plan: LoadPlan;
  selectedParcel: LoadPlanItem | null;
  onSelectParcel: (item: LoadPlanItem) => void;
};

export default function PlacementManifest({
  plan,
  selectedParcel,
  onSelectParcel,
}: PlacementManifestProps) {
  return (
    <div className="space-y-6">
      {selectedParcel ? (
        <section className="rounded-xl border border-blue-200 bg-blue-50/60 p-4 shadow-sm">
          <div className="flex items-center justify-between">
            <h3 className="text-sm font-semibold text-slate-900">
              Selected Parcel: {selectedParcel.trackingNumber}
            </h3>
            <span className="rounded-full bg-blue-600 px-2.5 py-0.5 text-xs font-medium text-white">
              {selectedParcel.isPlaced
                ? `Placed · Load #${selectedParcel.loadingSequence}`
                : "Unplaced"}
            </span>
          </div>
          <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-2 text-xs sm:grid-cols-3">
            <div>
              <dt className="text-slate-500">Oriented Dimensions</dt>
              <dd className="font-medium text-slate-900">
                {formatDimensionsM(
                  selectedParcel.orientedLengthM,
                  selectedParcel.orientedWidthM,
                  selectedParcel.orientedHeightM,
                )}
              </dd>
            </div>
            <div>
              <dt className="text-slate-500">Weight &amp; Fragility</dt>
              <dd className="font-medium text-slate-900">
                {selectedParcel.weightKg} kg ·{" "}
                {selectedParcel.fragile ? "Fragile" : "Standard"}
              </dd>
            </div>
            <div>
              <dt className="text-slate-500">Delivery Stop</dt>
              <dd className="font-medium text-slate-900">
                Stop #{selectedParcel.routeStopSequence ?? selectedParcel.deliverySequence}
                {selectedParcel.routeStopName ? ` · ${selectedParcel.routeStopName}` : ""}
              </dd>
            </div>
            <div>
              <dt className="text-slate-500">Coordinates (X, Y, Z)</dt>
              <dd className="font-medium text-slate-900">
                ({selectedParcel.positionXM}, {selectedParcel.positionYM},{" "}
                {selectedParcel.positionZM}) m
              </dd>
            </div>
            <div>
              <dt className="text-slate-500">Rotation (Yaw)</dt>
              <dd className="font-medium text-slate-900">
                {selectedParcel.rotationYawDeg}°
              </dd>
            </div>
            <div>
              <dt className="text-slate-500">Destination</dt>
              <dd className="font-medium text-slate-900">
                {selectedParcel.destination || "—"}
              </dd>
            </div>
          </dl>
        </section>
      ) : (
        <div className="flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-4 py-3 text-xs text-slate-500">
          <Info className="h-4 w-4 shrink-0 text-slate-400" />
          Click any parcel in the 3D cargo bay or manifest table to inspect its coordinates, rotation, and delivery sequence.
        </div>
      )}

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <h3 className="mb-3 flex flex-wrap items-center justify-between gap-2 text-sm font-semibold text-slate-900">
          <span className="flex items-center gap-2">
            <CheckCircle2 className="h-4 w-4 text-emerald-600" />
            Placed Parcels ({plan.placedParcels.length})
          </span>
          {plan.routeCode && (
            <span className="rounded-full bg-indigo-50 px-2.5 py-0.5 text-xs font-medium text-indigo-700">
              Route LIFO: {plan.routeCode}
            </span>
          )}
        </h3>

        {plan.placedParcels.length === 0 ? (
          <p className="text-sm text-slate-500">No parcels were placed.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[720px] text-left text-xs">
              <thead>
                <tr className="border-b border-slate-200 uppercase text-slate-500">
                  <th className="py-2 pr-3 font-medium">Load #</th>
                  <th className="py-2 pr-3 font-medium">Tracking #</th>
                  <th className="py-2 pr-3 font-medium">Stop #</th>
                  <th className="py-2 pr-3 font-medium">Dimensions (m)</th>
                  <th className="py-2 pr-3 font-medium">Coords (X, Y, Z m)</th>
                  <th className="py-2 pr-3 font-medium">Yaw</th>
                  <th className="py-2 pr-3 font-medium">Weight</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {plan.placedParcels.map((item) => {
                  const selected = selectedParcel?.parcelId === item.parcelId;
                  return (
                    <tr
                      key={item.parcelId}
                      onClick={() => onSelectParcel(item)}
                      className={`cursor-pointer ${
                        selected ? "bg-blue-50" : "hover:bg-slate-50"
                      }`}
                    >
                      <td className="py-2.5 pr-3 font-semibold text-slate-900">
                        #{item.loadingSequence}
                      </td>
                      <td className="py-2.5 pr-3 font-medium text-blue-600">
                        {item.trackingNumber}
                        {item.fragile && (
                          <span className="ml-1.5 rounded bg-amber-50 px-1.5 py-0.5 text-[10px] text-amber-700">
                            Fragile
                          </span>
                        )}
                      </td>
                      <td className="py-2.5 pr-3 text-slate-700">
                        Stop #{item.routeStopSequence ?? item.deliverySequence}
                        {item.routeStopName ? ` (${item.routeStopName})` : ""}
                      </td>
                      <td className="whitespace-nowrap py-2.5 pr-3 text-slate-700">
                        {selected ? item.orientedLengthM : Number(item.orientedLengthM.toFixed(4))} ×{" "}
                        {selected ? item.orientedWidthM : Number(item.orientedWidthM.toFixed(4))} ×{" "}
                        {selected ? item.orientedHeightM : Number(item.orientedHeightM.toFixed(4))}
                      </td>
                      <td className="whitespace-nowrap py-2.5 pr-3 font-mono text-slate-700">
                        ({item.positionXM}, {item.positionYM}, {item.positionZM})
                      </td>
                      <td className="py-2.5 pr-3 text-slate-700">
                        {item.rotationYawDeg}°
                      </td>
                      <td className="py-2.5 pr-3 text-slate-700">
                        {item.weightKg} kg
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {plan.unplacedParcels.length > 0 && (
        <section className="rounded-xl border border-amber-200 bg-amber-50/50 p-5 shadow-sm">
          <h3 className="mb-3 flex items-center gap-2 text-sm font-semibold text-amber-900">
            <AlertTriangle className="h-4 w-4 text-amber-600" />
            Unplaced Parcels ({plan.unplacedParcels.length})
          </h3>
          <div className="space-y-2">
            {plan.unplacedParcels.map((u) => (
              <div
                key={u.parcelId}
                className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-200 bg-white px-3 py-2 text-xs"
              >
                <div>
                  <span className="font-semibold text-slate-900">
                    {u.trackingNumber}
                  </span>
                  <span className="ml-2 text-slate-500">
                    {formatDimensionsM(u.orientedLengthM, u.orientedWidthM, u.orientedHeightM)} · {u.weightKg} kg
                  </span>
                </div>
                <span className="rounded-full border border-amber-200 bg-amber-50 px-2.5 py-0.5 font-medium text-amber-800">
                  {u.unplacedReason ?? "Unplaced"}
                </span>
              </div>
            ))}
          </div>
        </section>
      )}
    </div>
  );
}
