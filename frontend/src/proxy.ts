import { NextResponse, type NextRequest } from "next/server";
import { auth0, DEV_COOKIE } from "@/lib/auth0";

export async function proxy(request: NextRequest) {
  if (auth0) return auth0.middleware(request);

  // Local dev-login mode (no Auth0 configured).
  const { pathname } = request.nextUrl;
  if (pathname === "/auth/login") return NextResponse.redirect(new URL("/dev-login", request.url));
  if (pathname === "/auth/logout") {
    const res = NextResponse.redirect(new URL("/", request.url));
    res.cookies.delete(DEV_COOKIE);
    return res;
  }
  return NextResponse.next();
}

export const config = {
  matcher: ["/((?!_next/static|_next/image|favicon.ico|sitemap.xml|robots.txt).*)"],
};
