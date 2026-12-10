import type { AlertDetail } from "@/lib/types/alert";
import type {
  CreateRouteInput,
  CreateRouteStopInput,
  RouteDetail,
  RouteStop,
  RouteStopParcel,
  RouteSummary,
  UpdateRouteInput,
  UpdateRouteStopInput,
} from "@/lib/types/route";
// Reuses the shared request helper (API base URL, error handling) from the parcels API.
import { request } from "@/lib/api/parcels";

export async function getRoutes(): Promise<RouteSummary[]> {
  const response = await request("/api/routes");
  return response.json();
}

export async function getRoute(id: string): Promise<RouteDetail> {
  const response = await request(`/api/routes/${id}`);
  return response.json();
}

export async function createRoute(input: CreateRouteInput): Promise<RouteDetail> {
  const response = await request("/api/routes", {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function updateRoute(
  id: string,
  input: UpdateRouteInput,
): Promise<RouteDetail> {
  const response = await request(`/api/routes/${id}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function deleteRoute(id: string): Promise<void> {
  await request(`/api/routes/${id}`, { method: "DELETE" });
}

export async function addRouteStop(
  routeId: string,
  input: CreateRouteStopInput,
): Promise<RouteStop> {
  const response = await request(`/api/routes/${routeId}/stops`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function updateRouteStop(
  routeId: string,
  stopId: string,
  input: UpdateRouteStopInput,
): Promise<RouteStop> {
  const response = await request(`/api/routes/${routeId}/stops/${stopId}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function deleteRouteStop(
  routeId: string,
  stopId: string,
): Promise<void> {
  await request(`/api/routes/${routeId}/stops/${stopId}`, {
    method: "DELETE",
  });
}

export async function assignParcelToStop(
  routeId: string,
  stopId: string,
  parcelId: string,
): Promise<RouteStopParcel> {
  const response = await request(
    `/api/routes/${routeId}/stops/${stopId}/parcels/${parcelId}`,
    { method: "POST" },
  );
  return response.json();
}

export async function unassignParcelFromStop(
  routeId: string,
  stopId: string,
  parcelId: string,
): Promise<void> {
  await request(
    `/api/routes/${routeId}/stops/${stopId}/parcels/${parcelId}`,
    { method: "DELETE" },
  );
}

export type ReportDeliveryExceptionInput = {
  reason: string;
  actorDisplayName?: string;
};

export async function reportDeliveryException(
  routeId: string,
  stopId: string,
  parcelId: string,
  input: ReportDeliveryExceptionInput,
): Promise<AlertDetail> {
  const response = await request(
    `/api/routes/${routeId}/stops/${stopId}/parcels/${parcelId}/delivery-exception`,
    {
      method: "POST",
      body: JSON.stringify(input),
    },
  );
  return response.json();
}
