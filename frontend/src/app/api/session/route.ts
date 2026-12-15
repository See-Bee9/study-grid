import { NextRequest, NextResponse } from "next/server";
import { API_URL, SESSION_COOKIE, clientIp, fromThisSite, setSession } from "@/lib/session";

/** Teacher sign-in: checks the password with the API and keeps its token in an httpOnly cookie. */
export async function POST(req: NextRequest) {
  if (!fromThisSite(req.headers)) return NextResponse.json({ error: "cross_site" }, { status: 403 });
  const res = await fetch(`${API_URL}/api/auth/login`, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Forwarded-For": clientIp(req.headers) },
    body: await req.text(),
    cache: "no-store",
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok || !data.token) {
    return NextResponse.json({ error: data.error ?? "Sign-in failed. Try again." }, { status: res.status === 429 ? 429 : 401 });
  }
  const out = NextResponse.json({ user: data.user });
  setSession(out, data.token);
  return out;
}

export async function DELETE() {
  const out = new NextResponse(null, { status: 204 });
  out.cookies.delete(SESSION_COOKIE);
  return out;
}
