const XSRF_COOKIE_NAME = "XSRF-TOKEN";
export const CSRF_HEADER_NAME = "X-CSRF-TOKEN";
export const UNAUTHORIZED_EVENT = "cubetwin:unauthorized";

let cachedToken: string | null = null;
let inFlightPromise: Promise<string> | null = null;

export function readCookieValue(cookieHeader: string, name: string): string | null {
  if (!cookieHeader) return null;
  const prefix = `${name}=`;
  for (const part of cookieHeader.split(";")) {
    const trimmed = part.trim();
    if (trimmed.startsWith(prefix)) {
      const raw = trimmed.slice(prefix.length);
      if (!raw) return null;
      try {
        return decodeURIComponent(raw);
      } catch {
        return raw;
      }
    }
  }
  return null;
}

export function clearCachedCsrfToken(): void {
  cachedToken = null;
}

export function syncCsrfTokenFromCookie(): string | null {
  if (typeof document === "undefined") return cachedToken;
  const fromCookie = readCookieValue(document.cookie, XSRF_COOKIE_NAME);
  if (fromCookie) {
    cachedToken = fromCookie;
  }
  return cachedToken;
}

export async function ensureCsrfToken(forceRefresh = false): Promise<string> {
  if (!forceRefresh) {
    const existing = syncCsrfTokenFromCookie();
    if (existing) return existing;
  }

  if (inFlightPromise) {
    return inFlightPromise;
  }

  inFlightPromise = fetch("/api/auth/csrf", {
    method: "GET",
    credentials: "same-origin",
    cache: "no-store",
  })
    .then(async (res) => {
      if (!res.ok) {
        throw new Error(`Could not obtain CSRF token (${res.status}).`);
      }
      const data = (await res.json()) as { token?: string };
      const token = data.token ?? syncCsrfTokenFromCookie() ?? "";
      cachedToken = token || null;
      return token;
    })
    .finally(() => {
      inFlightPromise = null;
    });

  return inFlightPromise;
}

export function isMutatingMethod(method?: string): boolean {
  if (!method) return false;
  const upper = method.toUpperCase();
  return upper === "POST" || upper === "PUT" || upper === "PATCH" || upper === "DELETE";
}

export function emitUnauthorized(): void {
  if (typeof window !== "undefined") {
    window.dispatchEvent(new CustomEvent(UNAUTHORIZED_EVENT));
  }
}
