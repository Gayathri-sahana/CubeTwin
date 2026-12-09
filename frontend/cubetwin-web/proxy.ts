import { NextResponse, type NextRequest } from "next/server";

const PUBLIC_PATHS = ["/login", "/accept-invite"];
const AUTH_COOKIE_NAMES = ["__Host-cubetwin.auth", "cubetwin.auth"];

/**
 * Next.js 16 request proxy — strictly a UX redirect helper.
 * Checks only for auth cookie presence so unauthenticated browser navigations redirect to /login
 * without flashing protected layouts. The ASP.NET Core backend remains the sole security boundary.
 */
export function proxy(request: NextRequest) {
  const { pathname } = request.nextUrl;

  // Never intercept proxied API requests, static assets, or Next.js internals.
  if (
    pathname.startsWith("/api/") ||
    pathname.startsWith("/_next/") ||
    pathname.startsWith("/favicon") ||
    pathname.includes(".")
  ) {
    return NextResponse.next();
  }

  const hasAuthCookie = AUTH_COOKIE_NAMES.some((name) =>
    Boolean(request.cookies.get(name)?.value),
  );
  const isPublicPath = PUBLIC_PATHS.some(
    (p) => pathname === p || pathname.startsWith(`${p}/`),
  );

  if (!hasAuthCookie && !isPublicPath) {
    const loginUrl = request.nextUrl.clone();
    loginUrl.pathname = "/login";
    if (pathname !== "/") {
      loginUrl.searchParams.set("next", pathname);
    }
    return NextResponse.redirect(loginUrl);
  }

  return NextResponse.next();
}

export const config = {
  matcher: ["/((?!api|_next/static|_next/image|favicon.ico).*)"],
};
