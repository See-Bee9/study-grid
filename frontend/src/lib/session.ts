import "server-only";
import { cookies } from "next/headers";
import type { NextResponse } from "next/server";

/** The API's session token lives in an httpOnly cookie; the browser never reads it directly. */
export const SESSION_COOKIE = "sg_session";
export const API_URL = process.env.API_URL ?? "http://localhost:5080";

export type SessionUser = { name: string; role: "teacher" | "admin" };

/** The signed-in teacher's API token, or null. The API checks the signature; this only drops expired tokens. */
export async function getApiToken(): Promise<string | null> {
  const token = (await cookies()).get(SESSION_COOKIE)?.value;
  if (!token) return null;
  const claims = decode(token);
  if (!claims || (typeof claims.exp === "number" && claims.exp * 1000 < Date.now())) return null;
  return token;
}

/** Name and role from the session token, for the header. Not a security check: the API decides access. */
export async function getUser(): Promise<SessionUser | null> {
  const token = await getApiToken();
  const claims = token ? decode(token) : null;
  if (!claims) return null;
  return { name: String(claims.name ?? ""), role: claims.role === "admin" ? "admin" : "teacher" };
}

export function setSession(res: NextResponse, token: string) {
  const claims = decode(token);
  const maxAge = typeof claims?.exp === "number" ? Math.max(0, claims.exp - Math.floor(Date.now() / 1000)) : 12 * 3600;
  res.cookies.set(SESSION_COOKIE, token, {
    httpOnly: true,
    sameSite: "lax",
    secure: process.env.NODE_ENV === "production",
    path: "/",
    maxAge,
  });
}

function decode(token: string): Record<string, unknown> | null {
  try {
    const part = token.split(".")[1];
    return JSON.parse(Buffer.from(part, "base64url").toString("utf8"));
  } catch {
    return null;
  }
}

/**
 * The visitor's IP for the API's rate limits. nginx sets X-Real-IP; the last X-Forwarded-For entry is the one
 * nginx added, so a visitor can't pick their own by sending the header themselves.
 */
export function clientIp(headers: Headers): string {
  const real = headers.get("x-real-ip");
  if (real) return real.trim();
  const xff = headers.get("x-forwarded-for")?.split(",").map((s) => s.trim()).filter(Boolean);
  return xff?.at(-1) ?? "unknown";
}
