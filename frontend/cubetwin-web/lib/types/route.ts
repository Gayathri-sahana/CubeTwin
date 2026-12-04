import type { ParcelStatus } from "@/lib/types/parcel";
import type { TruckStatus } from "@/lib/types/truck";

export const routeStatuses = [
  "Planned",
  "InProgress",
  "Completed",
  "Cancelled",
] as const;

export type RouteStatus = (typeof routeStatuses)[number];

export const routeStatusLabels: Record<RouteStatus, string> = {
  Planned: "Planned",
  InProgress: "In Progress",
  Completed: "Completed",
  Cancelled: "Cancelled",
};

export const routeStopStatuses = [
  "Pending",
  "Arrived",
  "Completed",
  "Skipped",
] as const;

export type RouteStopStatus = (typeof routeStopStatuses)[number];

export const routeStopStatusLabels: Record<RouteStopStatus, string> = {
  Pending: "Pending",
  Arrived: "Arrived",
  Completed: "Completed",
  Skipped: "Skipped",
};

export function isActiveRouteStatus(status: RouteStatus): boolean {
  return status === "Planned" || status === "InProgress";
}

export function getAllowedRouteStatuses(current: RouteStatus): RouteStatus[] {
  switch (current) {
    case "Planned":
      return ["Planned", "InProgress", "Cancelled"];
    case "InProgress":
      return ["InProgress", "Completed", "Cancelled"];
    case "Completed":
      return ["Completed"];
    case "Cancelled":
      return ["Cancelled"];
  }
}

export function getAllowedStopStatuses(
  current: RouteStopStatus,
): RouteStopStatus[] {
  switch (current) {
    case "Pending":
      return ["Pending", "Arrived", "Completed", "Skipped"];
    case "Arrived":
      return ["Arrived", "Completed", "Skipped"];
    case "Completed":
      return ["Completed"];
    case "Skipped":
      return ["Skipped"];
  }
}

// Matches backend RouteTruckResponse
export type RouteTruck = {
  id: string;
  truckCode: string;
  registrationNumber: string;
  truckType: string;
  maxWeightCapacity: number;
  status: TruckStatus;
};

// Matches backend RouteStopParcelResponse
export type RouteStopParcel = {
  parcelId: string;
  trackingNumber: string;
  destination: string;
  weight: number;
  deliverySequence: number;
  fragile: boolean;
  status: ParcelStatus;
  assignedAt: string;
};

// Matches backend RouteStopResponse
export type RouteStop = {
  id: string;
  routeId: string;
  stopName: string;
  destination: string;
  address: string | null;
  sequenceNumber: number;
  status: RouteStopStatus;
  estimatedArrival: string | null;
  actualArrival: string | null;
  parcelCount: number;
  assignedWeight: number;
  parcels: RouteStopParcel[];
};

// Matches backend RouteSummaryResponse (GET /api/routes)
export type RouteSummary = {
  id: string;
  routeCode: string;
  routeName: string;
  truckId: string;
  truck: RouteTruck;
  status: RouteStatus;
  createdAt: string;
  updatedAt: string;
  stopCount: number;
  parcelCount: number;
  assignedWeight: number;
  remainingWeight: number;
};

// Matches backend RouteDetailResponse (GET /api/routes/{id})
export type RouteDetail = RouteSummary & {
  stops: RouteStop[];
};

// Matches backend CreateRouteRequest (POST /api/routes)
export type CreateRouteInput = {
  routeCode: string;
  routeName: string;
  truckId: string;
  status?: RouteStatus;
};

// Matches backend UpdateRouteRequest (PUT /api/routes/{id})
export type UpdateRouteInput = {
  routeCode: string;
  routeName: string;
  truckId: string;
  status: RouteStatus;
};

// Matches backend CreateRouteStopRequest (POST /api/routes/{routeId}/stops)
export type CreateRouteStopInput = {
  stopName: string;
  destination: string;
  address: string | null;
  sequenceNumber: number;
  status?: RouteStopStatus;
  estimatedArrival: string | null;
  actualArrival: string | null;
};

// Matches backend UpdateRouteStopRequest (PUT /api/routes/{routeId}/stops/{stopId})
export type UpdateRouteStopInput = {
  stopName: string;
  destination: string;
  address: string | null;
  sequenceNumber: number;
  status: RouteStopStatus;
  estimatedArrival: string | null;
  actualArrival: string | null;
};
