import { ApiError, request } from "@/lib/api/parcels";
import type { Parcel } from "@/lib/types/parcel";
import type {
  ConveyorVisionDashboard,
  ConveyorVisionParcel,
  ManualParcelRegistrationInput,
  MeasurementStatus,
  ProcessParcelImageInput,
  RegistrationMethod,
  UpdateEstimatedDimensionsInput,
  VerifyParcelMeasurementsInput,
} from "@/lib/types/conveyor-vision";

const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5113";

export async function getConveyorVisionDashboard(): Promise<ConveyorVisionDashboard> {
  const response = await request("/api/conveyor-vision/dashboard");
  return response.json();
}

export async function getConveyorVisionParcels(filters?: {
  search?: string;
  method?: RegistrationMethod | "All";
  status?: MeasurementStatus | "All";
  excludeVerified?: boolean;
}): Promise<ConveyorVisionParcel[]> {
  const params = new URLSearchParams();
  if (filters?.search?.trim()) params.set("search", filters.search.trim());
  if (filters?.method && filters.method !== "All") params.set("method", filters.method);
  if (filters?.status && filters.status !== "All") params.set("status", filters.status);
  if (filters?.excludeVerified) params.set("excludeVerified", "true");

  const query = params.toString();
  const path = query
    ? `/api/conveyor-vision/parcels?${query}`
    : "/api/conveyor-vision/parcels";
  const response = await request(path);
  return response.json();
}

export async function getConveyorVisionParcel(
  id: string,
): Promise<ConveyorVisionParcel> {
  const response = await request(`/api/conveyor-vision/parcels/${id}`);
  return response.json();
}

export async function getLoadPlannerReadyParcels(): Promise<Parcel[]> {
  const response = await request("/api/conveyor-vision/load-planner-ready");
  return response.json();
}

export async function registerManualParcel(
  input: ManualParcelRegistrationInput,
): Promise<ConveyorVisionParcel> {
  const response = await request("/api/conveyor-vision/parcels/manual", {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function uploadParcelImage(formData: FormData): Promise<ConveyorVisionParcel> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}/api/conveyor-vision/parcels/upload`, {
      method: "POST",
      body: formData,
      cache: "no-store",
    });
  } catch {
    throw new ApiError(
      "Cannot reach the CubeTwin API. Make sure the backend is running.",
      0,
    );
  }

  if (!response.ok) {
    let message = `Image upload failed (${response.status}).`;
    try {
      const body = await response.json();
      if (body?.detail) message = body.detail;
      else if (body?.title) message = body.title;
    } catch {
      // ignore non-JSON error
    }
    throw new ApiError(message, response.status);
  }

  return response.json();
}

export async function processParcelImage(
  id: string,
  input?: ProcessParcelImageInput,
): Promise<ConveyorVisionParcel> {
  const response = await request(`/api/conveyor-vision/parcels/${id}/process`, {
    method: "POST",
    body: JSON.stringify(input ?? {}),
  });
  return response.json();
}

export async function updateParcelMeasurements(
  id: string,
  input: UpdateEstimatedDimensionsInput,
): Promise<ConveyorVisionParcel> {
  const response = await request(`/api/conveyor-vision/parcels/${id}/measurements`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function verifyParcelMeasurements(
  id: string,
  input: VerifyParcelMeasurementsInput,
): Promise<ConveyorVisionParcel> {
  const response = await request(`/api/conveyor-vision/parcels/${id}/verify`, {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export function getParcelImageUrl(id: string): string {
  return `${API_BASE_URL}/api/conveyor-vision/parcels/${id}/image`;
}
