import { NextResponse } from "next/server";
import { API_URL, getApiToken } from "@/lib/session";

/**
 * Gives the host screen a two-minute token that only opens the live-game connection. The session token
 * itself stays in the httpOnly cookie and is never handed to page scripts.
 */
export async function GET() {
  const session = await getApiToken();
  if (!session) return NextResponse.json({ error: "signed_out" }, { status: 401 });
  const res = await fetch(`${API_URL}/api/hub-token`, { method: "POST", headers: { Authorization: `Bearer ${session}` }, cache: "no-store" });
  const data = await res.json().catch(() => ({}));
  if (!res.ok || !data.token) return NextResponse.json({ error: "signed_out" }, { status: 401 });
  return NextResponse.json({ token: data.token }, { headers: { "Cache-Control": "no-store" } });
}
