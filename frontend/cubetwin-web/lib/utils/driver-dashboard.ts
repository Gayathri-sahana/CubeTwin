import type { Parcel } from "../types/parcel";
import type { RouteDetail, RouteStop } from "../types/route";
import type { Truck } from "../types/truck";

export type DriverWorkspaceMode = "supervisor_preview" | "authenticated_driver";

/**
 * Represents how the Driver Dashboard resolves operational identity.
 * Until backend authentication is implemented, this remains in "supervisor_preview"
 * mode with authenticatedDriverId = null. Client-selected truck IDs are never used
 * as authorization.
 */
export interface DriverIdentityContext {
  mode: DriverWorkspaceMode;
  authenticatedDriverId: string | null;
}

export type ParcelDimensionInfo = Pick<
  Parcel,
  "lengthM" | "widthM" | "heightM"
> & {
  volumeM3: number | null;
};

export type DriverRouteProgress = {
  totalStops: number;
  completedStops: number;
  skippedStops: number;
  remainingStops: number;
  completionPct: number;
  totalParcels: number;
  totalLoadWeightKg: number;
  remainingWorkloadKg: number;
  remainingParcelCount: number;
  finalDestination: string | null;
  nextEta: string | null;
  finalEta: string | null;
};

export function calculateTruckVolumeM3(
  truck: Pick<Truck, "lengthM" | "widthM" | "heightM"> | null | undefined,
): number | null {
  if (!truck) return null;
  if (truck.lengthM <= 0 || truck.widthM <= 0 || truck.heightM <= 0) {
    return null;
  }
  return Math.round(truck.lengthM * truck.widthM * truck.heightM * 1000) / 1000;
}

export function sortStopsBySequence(stops: RouteStop[]): RouteStop[] {
  return [...stops].sort((a, b) => a.sequenceNumber - b.sequenceNumber);
}

export function computeDriverRouteProgress(
  detail: RouteDetail | null,
): DriverRouteProgress {
  if (!detail) {
    return {
      totalStops: 0,
      completedStops: 0,
      skippedStops: 0,
      remainingStops: 0,
      completionPct: 0,
      totalParcels: 0,
      totalLoadWeightKg: 0,
      remainingWorkloadKg: 0,
      remainingParcelCount: 0,
      finalDestination: null,
      nextEta: null,
      finalEta: null,
    };
  }

  const ordered = sortStopsBySequence(detail.stops);
  const completedStops = ordered.filter((s) => s.status === "Completed").length;
  const skippedStops = ordered.filter((s) => s.status === "Skipped").length;
  const openStops = ordered.filter(
    (s) => s.status === "Pending" || s.status === "Arrived",
  );
  const finishedStops = completedStops + skippedStops;
  const totalStops = ordered.length;
  const completionPct =
    totalStops > 0 ? Math.round((finishedStops / totalStops) * 100) : 0;

  const remainingWorkloadKg = openStops.reduce(
    (sum, s) => sum + (s.assignedWeight ?? 0),
    0,
  );
  const remainingParcelCount = openStops.reduce(
    (sum, s) => sum + (s.parcelCount ?? s.parcels.length),
    0,
  );
  const lastStop = ordered[ordered.length - 1] ?? null;
  const nextStopWithEta = openStops.find((s) => Boolean(s.estimatedArrival));

  return {
    totalStops,
    completedStops,
    skippedStops,
    remainingStops: openStops.length,
    completionPct,
    totalParcels: detail.parcelCount,
    totalLoadWeightKg: detail.assignedWeight,
    remainingWorkloadKg,
    remainingParcelCount,
    finalDestination: lastStop ? lastStop.destination : null,
    nextEta: nextStopWithEta?.estimatedArrival ?? null,
    finalEta: lastStop?.estimatedArrival ?? null,
  };
}

export function buildParcelLookupMap(
  parcels: Parcel[],
): Map<string, ParcelDimensionInfo> {
  const map = new Map<string, ParcelDimensionInfo>();
  for (const p of parcels) {
    const validDims = p.lengthM > 0 && p.widthM > 0 && p.heightM > 0;
    map.set(p.id, {
      lengthM: p.lengthM,
      widthM: p.widthM,
      heightM: p.heightM,
      volumeM3: validDims
        ? Math.round(p.lengthM * p.widthM * p.heightM * 1_000_000) / 1_000_000
        : null,
    });
  }
  return map;
}
