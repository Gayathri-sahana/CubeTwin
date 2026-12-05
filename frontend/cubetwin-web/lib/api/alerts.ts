import type {
  AlertActionInput,
  AlertActivityHistory,
  AlertDetail,
  AlertQueryParams,
  AlertSummary,
  AlertSummaryItem,
  AssignAlertInput,
  DismissAlertInput,
  EscalateAlertInput,
  PagedResponse,
  ResolveAlertInput,
} from "@/lib/types/alert";
// Reuses the shared request helper (API base URL, error handling) from the parcels API.
import { request } from "@/lib/api/parcels";

export async function getAlertSummary(): Promise<AlertSummary> {
  const response = await request("/api/alerts/summary");
  return response.json();
}

export async function getAlerts(
  params?: AlertQueryParams,
): Promise<PagedResponse<AlertSummaryItem>> {
  const search = new URLSearchParams();
  if (params?.category) search.set("category", params.category);
  if (params?.alertType) search.set("alertType", params.alertType);
  if (params?.severity) search.set("severity", params.severity);
  if (params?.status) search.set("status", params.status);
  if (params?.recipientRole) search.set("recipientRole", params.recipientRole);
  if (params?.assignedToRole) search.set("assignedToRole", params.assignedToRole);
  if (params?.activeOnly !== undefined) search.set("activeOnly", String(params.activeOnly));
  if (params?.search?.trim()) search.set("search", params.search.trim());
  if (params?.page) search.set("page", String(params.page));
  if (params?.pageSize) search.set("pageSize", String(params.pageSize));
  const query = search.toString();
  const response = await request(`/api/alerts${query ? `?${query}` : ""}`);
  return response.json();
}

export async function getAlert(id: string): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}`);
  return response.json();
}

export async function getAlertHistory(
  id: string,
): Promise<AlertActivityHistory[]> {
  const response = await request(`/api/alerts/${id}/history`);
  return response.json();
}

export async function acknowledgeAlert(
  id: string,
  input?: AlertActionInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/acknowledge`, {
    method: "POST",
    body: JSON.stringify(input ?? {}),
  });
  return response.json();
}

export async function assignAlert(
  id: string,
  input: AssignAlertInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/assign`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function reassignAlert(
  id: string,
  input: AssignAlertInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/reassign`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function startAlert(
  id: string,
  input?: AlertActionInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/start`, {
    method: "POST",
    body: JSON.stringify(input ?? {}),
  });
  return response.json();
}

export async function resolveAlert(
  id: string,
  input: ResolveAlertInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/resolve`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function dismissAlert(
  id: string,
  input: DismissAlertInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/dismiss`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function escalateAlert(
  id: string,
  input?: EscalateAlertInput,
): Promise<AlertDetail> {
  const response = await request(`/api/alerts/${id}/escalate`, {
    method: "POST",
    body: JSON.stringify(input ?? {}),
  });
  return response.json();
}
