import { request } from "@/lib/api/parcels";
import type {
  ControlTowerAskRequest,
  ControlTowerAskResponse,
  ControlTowerException,
  ControlTowerExceptionFilters,
  ControlTowerExplainExceptionResponse,
  ControlTowerOverview,
  ControlTowerRecommendationsResponse,
} from "@/lib/types/control-tower";

export async function getControlTowerOverview(): Promise<ControlTowerOverview> {
  const response = await request("/api/control-tower/overview");
  return response.json();
}

export async function getControlTowerExceptions(
  filters?: ControlTowerExceptionFilters,
): Promise<ControlTowerException[]> {
  const params = new URLSearchParams();
  if (filters?.severity) params.set("severity", filters.severity);
  if (filters?.category) params.set("category", filters.category);
  if (filters?.entityType) params.set("entityType", filters.entityType);

  const qs = params.toString();
  const response = await request(
    `/api/control-tower/exceptions${qs ? `?${qs}` : ""}`,
  );
  return response.json();
}

export async function getControlTowerException(
  id: string,
): Promise<ControlTowerException> {
  const response = await request(
    `/api/control-tower/exceptions/${encodeURIComponent(id)}`,
  );
  return response.json();
}

export async function explainControlTowerException(
  id: string,
): Promise<ControlTowerExplainExceptionResponse> {
  const response = await request(
    `/api/control-tower/exceptions/${encodeURIComponent(id)}/explain`,
    { method: "POST" },
  );
  return response.json();
}

export async function askControlTowerAi(
  input: ControlTowerAskRequest,
): Promise<ControlTowerAskResponse> {
  const response = await request("/api/control-tower/ask", {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function getControlTowerRecommendations(): Promise<ControlTowerRecommendationsResponse> {
  const response = await request("/api/control-tower/recommendations");
  return response.json();
}
