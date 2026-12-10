import { request } from "@/lib/api/parcels";
import { clearCachedCsrfToken, syncCsrfTokenFromCookie } from "@/lib/api/csrf";
import type { CurrentUser } from "@/lib/types/auth";

export async function getCurrentUser(): Promise<CurrentUser> {
  const response = await request("/api/auth/me");
  return response.json();
}

export async function login(email: string, password: string): Promise<CurrentUser> {
  const response = await request("/api/auth/login", {
    method: "POST",
    body: JSON.stringify({ email, password }),
  });
  // Backend refreshes XSRF-TOKEN cookie for the newly authenticated principal.
  clearCachedCsrfToken();
  syncCsrfTokenFromCookie();
  return response.json();
}

export async function logout(): Promise<void> {
  await request("/api/auth/logout", {
    method: "POST",
  });
  clearCachedCsrfToken();
  syncCsrfTokenFromCookie();
}

export async function validateInvitation(
  email: string,
  token: string,
): Promise<{ valid: boolean; email: string }> {
  const response = await request("/api/auth/invitations/validate", {
    method: "POST",
    body: JSON.stringify({ email, token }),
  });
  return response.json();
}

export async function acceptInvitation(
  email: string,
  token: string,
  password: string,
): Promise<{ message: string }> {
  const response = await request("/api/auth/invitations/accept", {
    method: "POST",
    body: JSON.stringify({ email, token, password }),
  });
  return response.json();
}
