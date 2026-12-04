import { Box, PackageCheck, PackageX, Scale } from "lucide-react";
import type { LoadPlan } from "@/lib/types/load-plan";

export default function UtilizationSummary({ plan }: { plan: LoadPlan }) {
  const totalCount = plan.parcelCount + plan.unplacedCount;

  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
      <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
        <div className="flex items-center justify-between">
          <p className="text-xs font-medium uppercase text-slate-500">
            Parcel Placement
          </p>
          <PackageCheck className="h-4 w-4 text-blue-600" />
        </div>
        <p className="mt-2 text-2xl font-semibold text-slate-900">
          {plan.parcelCount} / {totalCount}
        </p>
        <p className="mt-1 text-xs text-slate-500">
          {plan.parcelCount} placed · {plan.unplacedCount} unplaced
        </p>
      </div>

      <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
        <div className="flex items-center justify-between">
          <p className="text-xs font-medium uppercase text-slate-500">
            Weight Utilization
          </p>
          <Scale className="h-4 w-4 text-blue-600" />
        </div>
        <p className="mt-2 text-2xl font-semibold text-slate-900">
          {plan.weightUtilizationPct.toFixed(1)}%
        </p>
        <div className="mt-2 h-2 w-full overflow-hidden rounded-full bg-slate-100">
          <div
            className="h-full rounded-full bg-blue-600"
            style={{ width: `${Math.min(100, plan.weightUtilizationPct)}%` }}
          />
        </div>
        <p className="mt-1 text-xs text-slate-500">
          {plan.totalWeightKg} / {plan.maxWeightCapacityKg} kg ({plan.remainingWeightCapacityKg} kg free)
        </p>
      </div>

      <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
        <div className="flex items-center justify-between">
          <p className="text-xs font-medium uppercase text-slate-500">
            Volume Utilization
          </p>
          <Box className="h-4 w-4 text-emerald-600" />
        </div>
        <p className="mt-2 text-2xl font-semibold text-slate-900">
          {plan.volumeUtilizationPct.toFixed(1)}%
        </p>
        <div className="mt-2 h-2 w-full overflow-hidden rounded-full bg-slate-100">
          <div
            className="h-full rounded-full bg-emerald-600"
            style={{ width: `${Math.min(100, plan.volumeUtilizationPct)}%` }}
          />
        </div>
        <p className="mt-1 text-xs text-slate-500">
          {plan.usedVolumeM3.toFixed(3)} / {plan.truckVolumeM3.toFixed(3)} m³
        </p>
      </div>

      <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
        <div className="flex items-center justify-between">
          <p className="text-xs font-medium uppercase text-slate-500">
            Plan Status
          </p>
          <PackageX
            className={`h-4 w-4 ${
              plan.unplacedCount > 0 ? "text-amber-500" : "text-emerald-600"
            }`}
          />
        </div>
        <p className="mt-2 text-2xl font-semibold text-slate-900">
          {plan.isSaved ? plan.status : "Preview"}
        </p>
        <p className="mt-1 text-xs text-slate-500">
          {plan.isSaved ? plan.planCode : "Unsaved preview (save as draft or confirm)"}
        </p>
      </div>
    </div>
  );
}
