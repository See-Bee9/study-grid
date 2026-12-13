import { NextRequest, NextResponse } from "next/server";
import { API_URL, clientIp, getApiToken } from "@/lib/session";

/** Forwards browser error reports to the API's log, tagged with the user when signed in. */
export async function POST(req: NextRequest) {
  const body = await req.text();
  if (body.length > 64_000) return new NextResponse(null, { status: 413 });
  const token = await getApiToken().catch(() => null);
  try {
    await fetch(`${API_URL}/api/client-log`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        "X-Forwarded-For": clientIp(req.headers),
      },
      body,
      cache: "no-store",
    });
  } catch {
    // Logging must never break the page.
  }
  return new NextResponse(null, { status: 204 });
}
