import { NextResponse, type NextRequest } from "next/server";

/** Teacher pages send signed-out visitors to the login page. The API still checks every request itself. */
export function proxy(request: NextRequest) {
  if (!request.cookies.has("sg_session")) {
    const login = new URL("/login", request.url);
    login.searchParams.set("next", request.nextUrl.pathname + request.nextUrl.search);
    return NextResponse.redirect(login);
  }
  return NextResponse.next();
}

export const config = {
  matcher: ["/admin/:path*", "/host/:path*", "/boards/:path*", "/account/:path*", "/display/:path*"],
};
