import { NextResponse } from "next/server";
import { getApiToken } from "@/lib/session";

/** Gives the browser a short-lived API token so the host screen can open the live-game connection. */
export async function GET() {
  const token = await getApiToken();
  if (!token) return NextResponse.json({ error: "signed_out" }, { status: 401 });
  return NextResponse.json({ token }, { headers: { "Cache-Control": "no-store" } });
}
