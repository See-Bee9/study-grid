import { NextRequest, NextResponse } from "next/server";
import { API_URL, clientIp, fromThisSite, getApiToken } from "@/lib/session";

/** Backend-for-frontend: forwards /api/backend/* to the .NET API, adding the teacher's token when signed in. */
async function forward(req: NextRequest, ctx: { params: Promise<{ path: string[] }> }) {
  const { path } = await ctx.params;
  if (req.method !== "GET" && req.method !== "HEAD" && !fromThisSite(req.headers))
    return NextResponse.json({ error: "cross_site" }, { status: 403 });
  const token = await getApiToken();

  const url = `${API_URL}/api/${path.map(encodeURIComponent).join("/")}${req.nextUrl.search}`;
  const hasBody = req.method !== "GET" && req.method !== "HEAD";
  const res = await fetch(url, {
    method: req.method,
    headers: {
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      "X-Forwarded-For": clientIp(req.headers),
      ...(hasBody ? { "Content-Type": "application/json" } : {}),
    },
    body: hasBody ? await req.text() : undefined,
    cache: "no-store",
  });
  return new NextResponse(res.status === 204 ? null : await res.text(), {
    status: res.status,
    headers: { "Content-Type": res.headers.get("Content-Type") ?? "application/json" },
  });
}

export { forward as GET, forward as POST, forward as PUT, forward as DELETE };
