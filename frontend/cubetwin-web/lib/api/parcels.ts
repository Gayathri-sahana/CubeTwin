import type { Parcel, ParcelInput } from "@/lib/types/parcel";
import {
  clearCachedCsrfToken,
  CSRF_HEADER_NAME,
  emitUnauthorized,
  ensureCsrfToken,
  isMutatingMethod,
} from "@/lib/api/csrf";

// Error thrown for any failed request. The message is safe to show to users.
export class ApiError extends Error {
  status: number;
  title?: string;

  constructor(message: string, status: number, title?: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.title = title;
  }
}

// Turns a backend error response (ProblemDetails JSON) into a readable message.
async function readErrorPayload(response: Response): Promise<{ message: string; title?: string }> {
  try {
    const body = await response.json();
    const title = typeof body?.title === "string" ? body.title : undefined;
    if (body?.errors && typeof body.errors === "object") {
      const messages = Object.values(body.errors as Record<string, string[]>)
        .flat()
        .filter((m) => !m.startsWith("The JSON value could not be converted"));
      if (messages.length > 0) return { message: messages.join(" "), title };
      return { message: "Some of the values are invalid. Please check the form.", title };
    }
    if (body?.detail) return { message: body.detail, title };
    if (title) return { message: title, title };
  } catch {
    // Response had no JSON body; fall through to the generic message.
  }
  return { message: `The server returned an error (${response.status}).` };
}

async function executeFetch(path: string, options?: RequestInit, csrfToken?: string): Promise<Response> {
  const headers = new Headers(options?.headers);
  if (!headers.has("Content-Type") && !(options?.body instanceof FormData)) {
    headers.set("Content-Type", "application/json");
  }
  if (csrfToken) {
    headers.set(CSRF_HEADER_NAME, csrfToken);
  }

  try {
    return await fetch(path, {
      ...options,
      headers,
      credentials: "same-origin",
      cache: "no-store",
    });
  } catch {
    throw new ApiError(
      "Cannot reach the CubeTwin API. Make sure the backend is running.",
      0,
    );
  }
}

export async function request(path: string, options?: RequestInit): Promise<Response> {
  const mutating = isMutatingMethod(options?.method);
  const csrfToken = mutating ? await ensureCsrfToken() : undefined;

  let response = await executeFetch(path, options, csrfToken);

  // If a mutating call failed due to a stale CSRF token, refresh once and retry.
  if (mutating && response.status === 400) {
    const cloned = response.clone();
    const payload = await readErrorPayload(cloned);
    if (payload.title === "Invalid CSRF token") {
      clearCachedCsrfToken();
      const freshToken = await ensureCsrfToken(true);
      response = await executeFetch(path, options, freshToken);
    }
  }

  if (!response.ok) {
    if (response.status === 401 && !path.startsWith("/api/auth/")) {
      emitUnauthorized();
    }
    const { message, title } = await readErrorPayload(response);
    throw new ApiError(message, response.status, title);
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
