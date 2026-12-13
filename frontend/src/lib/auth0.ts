import "server-only";
import { cookies } from "next/headers";
import { Auth0Client } from "@auth0/nextjs-auth0/server";

/** Auth0 is used whenever AUTH0_DOMAIN is set. Without it the app runs in local dev-login mode. */
export const authEnabled = !!process.env.AUTH0_DOMAIN;

if (!authEnabled && process.env.NODE_ENV === "production") {
  console.warn("[auth] AUTH0_DOMAIN is not set. Dev login is active. Do not run like this in production.");
}

export const auth0 = authEnabled
  ? new Auth0Client({
      authorizationParameters: {
        audience: process.env.AUTH0_AUDIENCE,
        scope: "openid profile email offline_access",
      },
    })
  : null;

export const DEV_COOKIE = "sg_dev_user";

export type SessionUser = { email?: string; name?: string; picture?: string };

export async function getUser(): Promise<SessionUser | null> {
  if (auth0) {
    const session = await auth0.getSession();
    return session?.user ?? null;
  }
  const email = (await cookies()).get(DEV_COOKIE)?.value;
  return email ? { email, name: email.split("@")[0] } : null;
}

/** Access token for the .NET API, or null when signed out. */
export async function getApiToken(): Promise<string | null> {
  if (auth0) {
    try {
      const { token } = await auth0.getAccessToken();
      return token;
    } catch {
      return null;
    }
  }
  const email = (await cookies()).get(DEV_COOKIE)?.value;
  return email ? `dev:${email}` : null;
}
