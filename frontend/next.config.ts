import type { NextConfig } from "next";

const apiUrl = process.env.API_URL ?? "http://localhost:5080";

const nextConfig: NextConfig = {
  output: "standalone",
  // The AI-assistant (MCP) sign-in pages must not be shown inside another site's frame.
  async headers() {
    return [{ source: "/oauth/:path*", headers: [{ key: "X-Frame-Options", value: "DENY" }, { key: "Content-Security-Policy", value: "frame-ancestors 'none'" }] }];
  },
  // In production nginx sends these straight to the API. In development, Next forwards them.
  async rewrites() {
    if (process.env.NODE_ENV === "production") return [];
    return [
      { source: "/mcp", destination: `${apiUrl}/mcp` },
      { source: "/oauth/token", destination: `${apiUrl}/oauth/token` },
      { source: "/oauth/register", destination: `${apiUrl}/oauth/register` },
      { source: "/.well-known/:path*", destination: `${apiUrl}/.well-known/:path*` },
    ];
  },
};

export default nextConfig;
