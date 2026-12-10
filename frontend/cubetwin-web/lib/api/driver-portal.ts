import { request } from "@/lib/api/parcels";
import type { AlertDetail } from "@/lib/types/alert";
import type { DriverPortalProfile } from "@/lib/types/auth";
import type {
  DriverAssignedTruckInfo,
  DriverAssignmentHistoryItem,
} from "@/lib/types/driver";
import type {
  RouteDetail,
  RouteStop,
  RouteStopStatus,
  RouteSummary,
} from "@/lib/types/route";

export type DriverPortalDashboard = {
  driver: DriverPortalProfile;
  currentAssignment: DriverAssignedTruckInfo | null;
  routes: RouteSummary[];
  assignmentHistory: DriverAssignmentHistoryItem[];
};

export async function getDriverPortalDashboard(): Promise<DriverPortalDashboard> {
  const response = await request("/api/driver/me/dashboard");
  return response.json();
}

export async function getDriverPortalRoute(routeId: string): Promise<RouteDetail> {
  const response = await request(`/api/driver/me/routes/${routeId}`);
  return response.json();
}

export async function updateDriverPortalStopStatus(
  routeId: string,
  stopId: string,
  status: Extract<RouteStopStatus, "Arrived" | "Completed" | "Skipped">,
  actualArrival?: string | null,
): Promise<RouteStop> {
  const response = await request(
    `/api/driver/me/routes/${routeId}/stops/${stopId}`,
    {
      method: "PUT",
      body: JSON.stringify({ status, actualArrival: actualArrival ?? null }),
    },
  );
  return response.json();
}

export async function reportDriverPortalDeliveryException(
  routeId: string,
  stopId: string,
  parcelId: string,
  reason: string,
): Promise<AlertDetail> {
  const response = await request(
    `/api/driver/me/routes/${routeId}/stops/${stopId}/parcels/${parcelId}/delivery-exception`,
    {
      method: "POST",
      body: JSON.stringify({ reason }),
    },
  );
  return response.json();
}
