type CapacityLevel = {
  label: "Normal" | "High utilization" | "Near capacity" | "Full capacity";
  barClass: string;
  badgeClass: string;
};

// Calculates display utilization percentage from backend-provided weights.
// Safely returns 0 for zero/invalid capacity and clamps to [0, 100].
export function calculateCapacityUtilization(
  assignedWeight: number,
  maxWeightCapacity: number,
): number {
  if (
    !Number.isFinite(assignedWeight) ||
    !Number.isFinite(maxWeightCapacity) ||
    maxWeightCapacity <= 0
  ) {
    return 0;
  }
  const raw = (assignedWeight / maxWeightCapacity) * 100;
  return Math.min(100, Math.max(0, raw));
}

export function getCapacityLevel(percent: number): CapacityLevel {
  if (percent >= 100) {
    return {
      label: "Full capacity",
      barClass: "bg-red-500",
      badgeClass: "bg-red-50 text-red-700",
    };
  }
  if (percent >= 90) {
    return {
      label: "Near capacity",
      barClass: "bg-orange-500",
      badgeClass: "bg-orange-50 text-orange-700",
    };
  }
  if (percent >= 80) {
    return {
      label: "High utilization",
      barClass: "bg-amber-500",
      badgeClass: "bg-amber-50 text-amber-700",
    };
  }
  return {
    label: "Normal",
    barClass: "bg-emerald-500",
    badgeClass: "bg-emerald-50 text-emerald-700",
  };
}

function formatPercent(percent: number): number {
  if (percent <= 0) return 0;
  if (percent >= 100) return 100;
  return Math.min(99.9, Math.round(percent * 10) / 10);
}

type TruckCapacityBarProps = {
  assignedWeight: number;
  maxWeightCapacity: number;
  remainingWeight: number;
  compact?: boolean;
};

export default function TruckCapacityBar({
  assignedWeight,
  maxWeightCapacity,
  remainingWeight,
  compact = false,
}: TruckCapacityBarProps) {
  const percent = calculateCapacityUtilization(assignedWeight, maxWeightCapacity);
  const displayPercent = formatPercent(percent);
  const level = getCapacityLevel(percent);

  return (
    <div className={compact ? "min-w-[210px] space-y-1.5" : "space-y-2"}>
      <div className="flex items-baseline justify-between gap-2 text-xs">
        <span className="font-medium text-slate-900">
          {assignedWeight.toLocaleString()} / {maxWeightCapacity.toLocaleString()} kg
        </span>
        <span className="whitespace-nowrap font-medium text-slate-600">
          {displayPercent}% utilized
        </span>
      </div>

      <div
        role="progressbar"
        aria-label="Truck weight capacity utilization"
        aria-valuenow={displayPercent}
        aria-valuemin={0}
        aria-valuemax={100}
        className={`w-full overflow-hidden rounded-full bg-slate-100 ${compact ? "h-2" : "h-2.5"}`}
      >
        <div
          className={`h-full rounded-full transition-all ${level.barClass}`}
          style={{ width: `${percent}%` }}
        />
      </div>

      <div className="flex items-center justify-between gap-2 text-xs">
        <span className="text-slate-500">
          {remainingWeight.toLocaleString()} kg remaining
        </span>
        <span
          className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-[11px] font-medium ${level.badgeClass}`}
        >
          {level.label}
        </span>
      </div>
    </div>
  );
}
