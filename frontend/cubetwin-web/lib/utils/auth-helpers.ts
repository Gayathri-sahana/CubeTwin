import type { CurrentUser } from "@/lib/types/auth";

export type InvitationFragmentData = {
  email: string;
  token: string;
};

/**
 * Parses `#email=...&token=...` from a URL fragment (never from query strings).
 * Returns null if either email or token is missing/blank.
 */
export function parseInvitationFragment(hash: string): InvitationFragmentData | null {
  if (!hash) return null;
  const cleaned = hash.startsWith("#") ? hash.slice(1) : hash;
  if (!cleaned) return null;

  const params = new URLSearchParams(cleaned);
  const email = params.get("email")?.trim() ?? "";
  const token = params.get("token")?.trim() ?? "";

  if (!email || !token) return null;
  return { email, token };
}

export function isAdmin(user: CurrentUser | null): boolean {
  return user?.role === "Administrator";
}

export function isSupervisorOrAdmin(user: CurrentUser | null): boolean {
  if (!user) return false;
  return (
    user.role === "Administrator" ||
    (user.role === "OperationsStaff" && user.operationsDesignation === "Supervisor")
  );
}

export function isOperator(user: CurrentUser | null): boolean {
  return (
    user?.role === "OperationsStaff" && user.operationsDesignation === "Operator"
  );
}

export function isDriver(user: CurrentUser | null): boolean {
  return user?.role === "Driver";
}

export function getDefaultHomePath(user: CurrentUser | null): string {
  if (!user) return "/login";
  if (user.role === "Driver") return "/driver";
  return "/";
}

export function formatRoleBadge(user: CurrentUser): string {
  if (user.role === "Administrator") return "Administrator";
  if (user.role === "OperationsStaff") {
    return user.operationsDesignation
      ? `Operations · ${user.operationsDesignation}`
      : "Operations Staff";
  }
  return "Driver";
}

/**
 * UX route access check (backend remains the authoritative security boundary).
 */
export function canAccessRoute(user: CurrentUser | null, pathname: string): boolean {
  if (pathname === "/login" || pathname === "/accept-invite") return true;
  if (!user) return false;

  if (pathname === "/admin/users" || pathname.startsWith("/admin/users/")) {
    return isAdmin(user);
  }

  if (pathname === "/driver" || pathname.startsWith("/driver/")) {
    // Drivers use /driver self-service; Administrator and Supervisor may use Supervisor Preview;
    // Operators do not access /driver.
    return isDriver(user) || isSupervisorOrAdmin(user);
  }

  if (pathname === "/notifications" || pathname.startsWith("/notifications/")) {
    return true;
  }

  // All other operational routes are for Administrator & OperationsStaff only (not Driver).
  if (isDriver(user)) {
    return false;
  }

  return true;
}

const AUTH_ONLY_PATHS = ["/login", "/accept-invite"];

/**
 * Resolves a safe internal post-login destination from a `?next=` query parameter.
 * Rejects external URLs, protocol-relative URLs, backslashes, control characters,
 * auth-only pages (to avoid redirect loops), and routes disallowed for the user's role.
 */
export function resolvePostLoginPath(
  user: CurrentUser | null,
  nextParam: string | null | undefined,
): string {
  const fallback = getDefaultHomePath(user);
  if (!user || !nextParam) return fallback;

  const trimmed = nextParam.trim();
  if (
    !trimmed.startsWith("/") ||
    trimmed.startsWith("//") ||
    trimmed.includes("\\") ||
    /[\u0000-\u001f\u007f]/.test(trimmed)
  ) {
    return fallback;
  }

  const pathname = trimmed.split(/[?#]/, 1)[0] || "/";
  if (
    AUTH_ONLY_PATHS.some(
      (p) => pathname === p || pathname.startsWith(`${p}/`),
    )
  ) {
    return fallback;
  }

  return canAccessRoute(user, pathname) ? trimmed : fallback;
}

/**
 * Returns the alert detail href for a notification if the user's role can access `/alerts/{id}`,
 * or null when no valid destination exists (e.g., Driver accounts).
 */
export function getNotificationAlertHref(
  user: CurrentUser | null,
  alertId: string,
): string | null {
  if (!user || !alertId) return null;
  const href = `/alerts/${alertId}`;
  return canAccessRoute(user, href) ? href : null;
}

/**
 * Returns true only for an authenticated Administrator, Supervisor, or Operator.
 * Anonymous users, loading sessions, and Drivers must never connect to ControlTowerHub.
 */
export function canConnectControlTowerRealtime(
  authStatus: "loading" | "authenticated" | "unauthenticated",
  user: CurrentUser | null,
): boolean {
  if (authStatus !== "authenticated" || !user) return false;
  return (
    user.role === "Administrator" ||
    (user.role === "OperationsStaff" &&
      (user.operationsDesignation === "Supervisor" ||
        user.operationsDesignation === "Operator"))
  );
}
