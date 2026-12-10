import type { NextConfig } from "next";

const apiInternalUrl = (
  process.env.API_INTERNAL_URL ?? "http://localhost:5113"
).replace(/\/+$/, "");

const nextConfig: NextConfig = {
  output: "standalone",
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
  async rewrites() {
    // Same-origin proxy for REST API calls (preserves cookies, Set-Cookie, X-CSRF-TOKEN,
    // Content-Type, Cache-Control, JSON, and multipart/form-data bodies without exposing API_INTERNAL_URL).
    // Only /api/* is proxied; frontend page routes are never forwarded to ASP.NET Core.
    return [
      {
        source: "/api/:path*",
        destination: `${apiInternalUrl}/api/:path*`,
      },
    ];
  },
};

export default nextConfig;
