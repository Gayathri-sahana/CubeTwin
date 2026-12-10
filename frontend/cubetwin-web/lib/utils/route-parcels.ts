import type { Parcel } from "../types/parcel";

/**
 * Returns active (non-Delivered) parcels assigned to the given truck code.
 * Delivered parcels retain their historical truckId but are not eligible for route stop assignment.
 */
export function getActiveTruckParcels(
  parcels: Parcel[],
  routeTruckCode: string | null,
): Parcel[] {
  if (!routeTruckCode) return [];
  const normalizedCode = routeTruckCode.toUpperCase();
  return parcels.filter(
    (p) =>
      p.truckId !== null &&
      p.truckId.toUpperCase() === normalizedCode &&
      p.status !== "Delivered",
  );
}

/**
 * Returns active (non-Delivered) parcels that are either unassigned or assigned to the given truck code,
 * and are not already assigned to a stop in the current route.
 */
export function getAssignableParcelsForRoute(
  parcels: Parcel[],
  routeTruckCode: string | null,
  assignedParcelIdsInRoute: ReadonlySet<string>,
): Parcel[] {
  if (!routeTruckCode) return [];
  const normalizedCode = routeTruckCode.toUpperCase();
  return parcels.filter(
    (p) =>
      p.status !== "Delivered" &&
      !assignedParcelIdsInRoute.has(p.id) &&
      (p.truckId === null || p.truckId.toUpperCase() === normalizedCode),
  );
}
