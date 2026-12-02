import type { Parcel, ParcelInput } from "@/lib/types/parcel";

const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5113";

// Error thrown for any failed request. The message is safe to show to users.
export class ApiError extends Error {
  status: number;

  constructor(message: string, status: number) {
    super(message);
    this.name = "ApiError";
    this.status = status;
  }
}

// Turns a backend error response (ProblemDetails JSON) into a readable message.
async function readErrorMessage(response: Response): Promise<string> {
  try {
    const body = await response.json();
    if (body?.errors && typeof body.errors === "object") {
      const messages = Object.values(body.errors as Record<string, string[]>)
        .flat()
        .filter((m) => !m.startsWith("The JSON value could not be converted"));
      if (messages.length > 0) return messages.join(" ");
      return "Some of the values are invalid. Please check the form.";
    }
    if (body?.detail) return body.detail;
    if (body?.title) return body.title;
  } catch {
    // Response had no JSON body; fall through to the generic message.
  }
  return `The server returned an error (${response.status}).`;
}

export async function request(path: string, options?: RequestInit): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      ...options,
      headers: { "Content-Type": "application/json", ...options?.headers },
      cache: "no-store",
    });
  } catch {
    throw new ApiError(
      "Cannot reach the CubeTwin API. Make sure the backend is running.",
      0,
    );
  }
  if (!response.ok) {
    throw new ApiError(await readErrorMessage(response), response.status);
  }
  return response;
}

export async function getParcels(): Promise<Parcel[]> {
  const response = await request("/api/parcels");
  return response.json();
}

export async function getParcel(id: string): Promise<Parcel> {
  const response = await request(`/api/parcels/${id}`);
  return response.json();
}

export async function createParcel(parcel: ParcelInput): Promise<Parcel> {
  const response = await request("/api/parcels", {
    method: "POST",
    body: JSON.stringify(parcel),
  });
  return response.json();
}

export async function updateParcel(
  id: string,
  parcel: ParcelInput,
): Promise<Parcel> {
  const response = await request(`/api/parcels/${id}`, {
    method: "PUT",
    body: JSON.stringify(parcel),
  });
  return response.json();
}

export async function deleteParcel(id: string): Promise<void> {
  await request(`/api/parcels/${id}`, { method: "DELETE" });
}
