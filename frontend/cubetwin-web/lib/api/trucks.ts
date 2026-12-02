import type { Truck, TruckInput } from "@/lib/types/truck";
// Reuses the shared request helper (API base URL, error handling) from the parcels API.
import { request } from "@/lib/api/parcels";

export async function getTrucks(): Promise<Truck[]> {
  const response = await request("/api/trucks");
  return response.json();
}

export async function getTruck(id: string): Promise<Truck> {
  const response = await request(`/api/trucks/${id}`);
  return response.json();
}

export async function createTruck(truck: TruckInput): Promise<Truck> {
  const response = await request("/api/trucks", {
    method: "POST",
    body: JSON.stringify(truck),
  });
  return response.json();
}

export async function updateTruck(id: string, truck: TruckInput): Promise<Truck> {
  const response = await request(`/api/trucks/${id}`, {
    method: "PUT",
    body: JSON.stringify(truck),
  });
  return response.json();
}

export async function deleteTruck(id: string): Promise<void> {
  await request(`/api/trucks/${id}`, { method: "DELETE" });
}
