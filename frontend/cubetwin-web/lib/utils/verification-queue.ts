import type { ConveyorVisionParcel } from "../types/conveyor-vision";

/**
 * Returns only IMAGE parcels that still require AI image processing (PENDING).
 * Excludes VERIFIED parcels and already-processed (ESTIMATED) parcels.
 */
export function filterPendingProcessingParcels(
  parcels: ConveyorVisionParcel[],
): ConveyorVisionParcel[] {
  return parcels.filter((p) => p.measurementStatus === "PENDING");
}

/**
 * Returns only parcels that still require measurement verification (PENDING or ESTIMATED).
 */
export function filterPendingVerificationParcels(
  parcels: ConveyorVisionParcel[],
): ConveyorVisionParcel[] {
  return parcels.filter((p) => p.measurementStatus !== "VERIFIED");
}

/**
 * Selects the next pending parcel ID from the verification queue.
 * Prefers `preferredId` only if it is still pending verification; otherwise falls back
 * to `previousId` (if still pending) or the first pending parcel in the queue.
 */
export function selectNextPendingParcelId(
  pendingParcels: ConveyorVisionParcel[],
  options?: { preferredId?: string | null; previousId?: string | null },
): string {
  const preferredId = options?.preferredId;
  if (preferredId && pendingParcels.some((p) => p.id === preferredId)) {
    return preferredId;
  }

  const previousId = options?.previousId;
  if (previousId && pendingParcels.some((p) => p.id === previousId)) {
    return previousId;
  }

  return pendingParcels[0]?.id ?? "";
}
