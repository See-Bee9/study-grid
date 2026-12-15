import { NextRequest, NextResponse } from "next/server";
import { API_URL, clientIp, fromThisSite, setSession } from "@/lib/session";

const target = (token: string) => `${API_URL}/api/auth/invite/${encodeURIComponent(token)}`;

/** What an invite link is for (new account or password reset), or that it has expired. */
export async function GET(req: NextRequest, ctx: { params: Promise<{ token: string }> }) {
  const { token } = await ctx.params;
  const res = await fetch(target(token), { headers: { "X-Forwarded-For": clientIp(req.headers) }, cache: "no-store" });
  return new NextResponse(await res.text(), { status: res.status, headers: { "Content-Type": "application/json" } });
}

/** Uses the invite (creates the account or sets the new password) and signs the teacher in. */
export async function POST(req: NextRequest, ctx: { params: Promise<{ token: string }> }) {
  const { token } = await ctx.params;
  if (!fromThisSite(req.headers)) return NextResponse.json({ error: "cross_site" }, { status: 403 });
  const res = await fetch(target(token), {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Forwarded-For": clientIp(req.headers) },
    body: await req.text(),
    cache: "no-store",
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok || !data.token) return NextResponse.json({ error: data.error ?? "That didn't work. Try again." }, { status: res.status });
  const out = NextResponse.json({ user: data.user });
  setSession(out, data.token);
  return out;
}
