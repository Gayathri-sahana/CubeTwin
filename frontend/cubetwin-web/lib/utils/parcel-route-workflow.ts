import type { LoadPlan } from "../types/load-plan";
import type { Parcel, ParcelInput } from "../types/parcel";
import type { RouteStop, RouteSummary } from "../types/route";

export type RouteSelectionPayload = {
  routeId: string;
  stopId: string;
};

export type ParcelSaveWorkflowResult =
  | {
      status: "completed";
      parcel: Parcel;
      routeAssigned: boolean;
    }
  | {
      status: "partial_failure";
      parcel: Parcel;
      errorMessage: string;
    };

/**
 * Filters routes belonging to the selected truck.
 * For Add Parcel, only Planned routes are eligible; for Edit Parcel, active (Planned or InProgress) routes are eligible.
 */
export function getRoutesForTruck(
  routes: RouteSummary[],
  truckId: string | null | undefined,
  includeInProgress = false,
): RouteSummary[] {
  if (!truckId) return [];
  return routes.filter(
    (r) =>
      r.truckId === truckId &&
      (r.status === "Planned" || (includeInProgress && r.status === "InProgress")),
  );
}

export function getPlannedRoutesForTruck(
  routes: RouteSummary[],
  truckId: string | null | undefined,
): RouteSummary[] {
  return getRoutesForTruck(routes, truckId, false);
}

/**
 * Returns stops on the selected route that are open for parcel assignment, ordered by sequenceNumber.
 */
export function getAssignableStopsForParcelIntake(
  stops: RouteStop[],
): RouteStop[] {
  return [...stops]
    .filter((s) => s.status === "Pending" || s.status === "Arrived")
    .sort((a, b) => a.sequenceNumber - b.sequenceNumber);
}

/**
 * Returns the active Confirmed or Dispatched loading plan locking the parcel, if any.
 */
export function findConfirmedLoadPlanForParcel(
  plans: LoadPlan[],
  parcelId: string,
): LoadPlan | null {
  return (
    plans.find(
      (lp) =>
        (lp.status === "Confirmed" || lp.status === "Dispatched") &&
        lp.placedParcels.some((item) => item.parcelId === parcelId),
    ) ?? null
  );
}

/**
 * Derives parcel destination and deliverySequence from the selected route stop,
 * or falls back to safe defaults / existing parcel metadata when no stop is selected.
 */
export function deriveParcelDestinationAndSequence(
  stop: RouteStop | null,
  fallback?: { destination?: string; deliverySequence?: number },
): {
  destination: string;
  deliverySequence: number;
} {
  if (!stop) {
    return {
      destination: fallback?.destination?.trim() || "Hub Intake",
      deliverySequence:
        fallback?.deliverySequence && fallback.deliverySequence > 0
          ? fallback.deliverySequence
          : 1,
    };
  }
  return {
    destination: stop.destination,
    deliverySequence: stop.sequenceNumber,
  };
}

/**
 * Creates a parcel and optionally assigns it to a Planned route stop using RoutesController.AssignParcel.
 */
export async function createParcelWithOptionalRoute(
  input: ParcelInput,
  routeSelection: RouteSelectionPayload | null,
  createFn: (payload: ParcelInput) => Promise<Parcel>,
  assignFn: (routeId: string, stopId: string, parcelId: string) => Promise<unknown>,
): Promise<ParcelSaveWorkflowResult> {
  const created = await createFn(input);

  if (!routeSelection) {
    return { status: "completed", parcel: created, routeAssigned: false };
  }

  try {
    await assignFn(routeSelection.routeId, routeSelection.stopId, created.id);
    return { status: "completed", parcel: created, routeAssigned: true };
  } catch (err) {
    return {
      status: "partial_failure",
      parcel: created,
      errorMessage:
        err instanceof Error
          ? err.message
          : "Parcel was created, but assigning it to the route stop failed.",
    };
  }
}

/**
 * Updates an existing parcel and synchronizes route-stop assignment changes using existing
 * unassignParcelFromStop, updateParcel, and assignParcelToStop APIs.
 */
export async function updateParcelWithRouteReassignment(
  parcelId: string,
  input: ParcelInput,
  previousRoute: RouteSelectionPayload | null,
  nextRoute: RouteSelectionPayload | null,
  updateFn: (id: string, payload: ParcelInput) => Promise<Parcel>,
  unassignFn: (routeId: string, stopId: string, parcelId: string) => Promise<unknown>,
  assignFn: (routeId: string, stopId: string, parcelId: string) => Promise<unknown>,
): Promise<ParcelSaveWorkflowResult> {
  const routeChanged =
    (previousRoute?.routeId ?? null) !== (nextRoute?.routeId ?? null) ||
    (previousRoute?.stopId ?? null) !== (nextRoute?.stopId ?? null);

  if (routeChanged && previousRoute) {
    await unassignFn(previousRoute.routeId, previousRoute.stopId, parcelId);
  }

  const updated = await updateFn(parcelId, input);

  if (!nextRoute || !routeChanged) {
    return {
      status: "completed",
      parcel: updated,
      routeAssigned: Boolean(nextRoute),
    };
  }

  try {
    await assignFn(nextRoute.routeId, nextRoute.stopId, updated.id);
    return { status: "completed", parcel: updated, routeAssigned: true };
  } catch (err) {
    return {
      status: "partial_failure",
      parcel: updated,
      errorMessage:
        err instanceof Error
          ? err.message
          : "Parcel was updated, but assigning it to the new route stop failed.",
    };
  }
}
