import { request } from "@/lib/api/parcels";
import type { GenerateLoadPlanRequest, LoadPlan } from "@/lib/types/load-plan";

export async function generateLoadPlan(
  input: GenerateLoadPlanRequest,
): Promise<LoadPlan> {
  const response = await request("/api/load-plans/generate", {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function getLoadPlans(): Promise<LoadPlan[]> {
  const response = await request("/api/load-plans");
  return response.json();
}

export async function getLoadPlan(id: string): Promise<LoadPlan> {
  const response = await request(`/api/load-plans/${id}`);
  return response.json();
}

export async function confirmLoadPlan(id: string): Promise<LoadPlan> {
  const response = await request(`/api/load-plans/${id}/confirm`, {
    method: "POST",
  });
  return response.json();
}

export async function deleteLoadPlan(id: string): Promise<void> {
  await request(`/api/load-plans/${id}`, { method: "DELETE" });
}
