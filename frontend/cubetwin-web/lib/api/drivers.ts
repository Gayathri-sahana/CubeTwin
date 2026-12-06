import { request } from "@/lib/api/parcels";
import type {
  CreateDriverInput,
  DriverAssignmentHistoryItem,
  DriverAvailabilityStatus,
  DriverDetail,
  DriverSummary,
  TruckAssignedDriver,
  UpdateDriverInput,
} from "@/lib/types/driver";

async function jsonRequest<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await request(path, init);
  return response.json();
}

export function getDrivers(params?: {
  availability?: DriverAvailabilityStatus;
  search?: string;
}): Promise<DriverSummary[]> {
  const qs = new URLSearchParams();
  if (params?.availability) qs.set("availability", params.availability);
  if (params?.search) qs.set("search", params.search);
  const query = qs.toString();
  return jsonRequest<DriverSummary[]>(`/api/drivers${query ? `?${query}` : ""}`);
}

export function getDriver(id: string): Promise<DriverDetail> {
  return jsonRequest<DriverDetail>(`/api/drivers/${id}`);
}

export function createDriver(input: CreateDriverInput): Promise<DriverDetail> {
  return jsonRequest<DriverDetail>("/api/drivers", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function updateDriver(id: string, input: UpdateDriverInput): Promise<DriverDetail> {
  return jsonRequest<DriverDetail>(`/api/drivers/${id}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export function activateDriver(id: string): Promise<DriverSummary> {
  return jsonRequest<DriverSummary>(`/api/drivers/${id}/activate`, {
    method: "POST",
  });
}

export function deactivateDriver(id: string): Promise<DriverSummary> {
  return jsonRequest<DriverSummary>(`/api/drivers/${id}/deactivate`, {
    method: "POST",
  });
}

export function getAssignmentHistory(params?: {
  driverId?: string;
  truckId?: string;
}): Promise<DriverAssignmentHistoryItem[]> {
  const qs = new URLSearchParams();
  if (params?.driverId) qs.set("driverId", params.driverId);
  if (params?.truckId) qs.set("truckId", params.truckId);
  const query = qs.toString();
  return jsonRequest<DriverAssignmentHistoryItem[]>(
    `/api/drivers/assignments/history${query ? `?${query}` : ""}`
  );
}

export function assignDriverToTruck(
  driverId: string,
  truckId: string
): Promise<DriverAssignmentHistoryItem> {
  return jsonRequest<DriverAssignmentHistoryItem>("/api/drivers/assignments", {
    method: "POST",
    body: JSON.stringify({ driverId, truckId }),
  });
}

export function releaseDriverAssignment(
  assignmentId: string
): Promise<DriverAssignmentHistoryItem> {
  return jsonRequest<DriverAssignmentHistoryItem>(
    `/api/drivers/assignments/${assignmentId}/release`,
    {
      method: "POST",
    }
  );
}

export function getTruckAssignedDriver(truckId: string): Promise<TruckAssignedDriver> {
  return jsonRequest<TruckAssignedDriver>(`/api/trucks/${truckId}/driver`);
}

export function setTruckAssignedDriver(
  truckId: string,
  driverId: string | null
): Promise<TruckAssignedDriver> {
  return jsonRequest<TruckAssignedDriver>(`/api/trucks/${truckId}/driver`, {
    method: "PUT",
    body: JSON.stringify({ driverId }),
  });
}
