import { NextRequest, NextResponse } from "next/server";
import { getApiToken } from "@/lib/auth0";

const API_URL = process.env.API_URL ?? "http://localhost:5080";

/** Forwards browser error reports to the API's log, tagged with the user when signed in. */
export async function POST(req: NextRequest) {
  const body = await req.text();
  if (body.length > 64_000) return new NextResponse(null, { status: 413 });
  const token = await getApiToken().catch(() => null);
  const forwardedFor = req.headers.get("x-forwarded-for");
  try {
    await fetch(`${API_URL}/api/client-log`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...(forwardedFor ? { "X-Forwarded-For": forwardedFor } : {}),
      },
      body,
      cache: "no-store",
    });
  } catch {
    // Logging must never break the page.
  }
  return new NextResponse(null, { status: 204 });
}
