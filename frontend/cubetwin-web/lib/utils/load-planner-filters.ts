import type { Parcel } from "../types/parcel";
import type { RouteDetail } from "../types/route";

/**
 * Returns true if the parcel is eligible to be loaded onto the given truck
 * (unassigned or already assigned to that truck).
 */
export function isParcelEligibleForTruck(
  parcel: Parcel,
  selectedTruckCode: string | null,
): boolean {
  if (parcel.truckId === null) return true;
  return (
    selectedTruckCode !== null &&
    parcel.truckId.toUpperCase() === selectedTruckCode.toUpperCase()
  );
}

/**
 * Filters Load-Planner-ready parcels for the current planning session:
 * 1. Excludes parcels assigned to any other truck.
 * 2. When a route is selected, additionally restricts parcels to open (Pending or Arrived)
 *    stops on that route.
 */
export function filterEligibleParcelsForSession(
  parcels: Parcel[],
  selectedTruckCode: string | null,
  selectedRouteDetail: RouteDetail | null,
): Parcel[] {
  const truckFiltered = parcels.filter((p) =>
    isParcelEligibleForTruck(p, selectedTruckCode),
  );

  if (!selectedRouteDetail) {
    return truckFiltered;
  }

  const openRouteParcelIds = new Set(
    selectedRouteDetail.stops
      .filter((s) => s.status === "Pending" || s.status === "Arrived")
      .flatMap((s) => s.parcels.map((sp) => sp.parcelId)),
  );

  return truckFiltered.filter((p) => openRouteParcelIds.has(p.id));
}
