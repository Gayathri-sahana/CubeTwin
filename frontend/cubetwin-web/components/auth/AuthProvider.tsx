"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from "react";
import { usePathname, useRouter } from "next/navigation";
import { getCurrentUser, login as apiLogin, logout as apiLogout } from "@/lib/api/auth";
import { UNAUTHORIZED_EVENT } from "@/lib/api/csrf";
import { stopControlTowerRealtime } from "@/lib/signalr/control-tower-connection";
import type { CurrentUser } from "@/lib/types/auth";
import {
  canAccessRoute,
  getDefaultHomePath,
  resolvePostLoginPath,
} from "@/lib/utils/auth-helpers";

type AuthStatus = "loading" | "authenticated" | "unauthenticated";

type AuthContextValue = {
  user: CurrentUser | null;
  status: AuthStatus;
  refreshUser: () => Promise<CurrentUser | null>;
  signIn: (email: string, password: string) => Promise<CurrentUser>;
  signOut: () => Promise<void>;
};

const AuthContext = createContext<AuthContextValue | null>(null);

const PUBLIC_PATHS = ["/login", "/accept-invite"];

function isPublicPath(pathname: string): boolean {
  return PUBLIC_PATHS.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const [user, setUser] = useState<CurrentUser | null>(null);
  const [status, setStatus] = useState<AuthStatus>("loading");

  const refreshUser = useCallback(async (): Promise<CurrentUser | null> => {
    try {
      const current = await getCurrentUser();
      setUser(current);
      setStatus("authenticated");
      return current;
    } catch {
      setUser(null);
      setStatus("unauthenticated");
      return null;
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    getCurrentUser()
      .then((current) => {
        if (cancelled) return;
        setUser(current);
        setStatus("authenticated");
      })
      .catch(() => {
        if (cancelled) return;
        setUser(null);
        setStatus("unauthenticated");
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // Listen for 401 responses emitted by the shared API client or SignalR negotiate.
  useEffect(() => {
    function handleUnauthorized() {
      void stopControlTowerRealtime();
      setUser(null);
      setStatus("unauthenticated");
      if (!isPublicPath(pathname)) {
        router.replace("/login");
      }
    }
    window.addEventListener(UNAUTHORIZED_EVENT, handleUnauthorized);
    return () => {
      window.removeEventListener(UNAUTHORIZED_EVENT, handleUnauthorized);
    };
  }, [pathname, router]);

  // UX route guard: redirect unauthenticated or disallowed role routes cleanly.
  useEffect(() => {
    if (status === "loading") return;

    if (status === "unauthenticated" && !isPublicPath(pathname)) {
      const nextParam = pathname && pathname !== "/" ? `?next=${encodeURIComponent(pathname)}` : "";
      router.replace(`/login${nextParam}`);
      return;
    }

    if (status === "authenticated" && user) {
      if (pathname === "/login") {
        const nextParam =
          typeof window !== "undefined"
            ? new URLSearchParams(window.location.search).get("next")
            : null;
        router.replace(resolvePostLoginPath(user, nextParam));
        return;
      }
      if (!canAccessRoute(user, pathname)) {
        router.replace(getDefaultHomePath(user));
      }
    }
  }, [status, user, pathname, router]);

  const signIn = useCallback(async (email: string, password: string): Promise<CurrentUser> => {
    const loggedIn = await apiLogin(email, password);
    setUser(loggedIn);
    setStatus("authenticated");
    return loggedIn;
  }, []);

  const signOut = useCallback(async (): Promise<void> => {
    void stopControlTowerRealtime();
    try {
      await apiLogout();
    } finally {
      setUser(null);
      setStatus("unauthenticated");
      router.replace("/login");
    }
  }, [router]);

  return (
    <AuthContext.Provider value={{ user, status, refreshUser, signIn, signOut }}>
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error("useAuth must be used within an AuthProvider.");
  }
  return ctx;
}
