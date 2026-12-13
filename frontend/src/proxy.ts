import { NextResponse, type NextRequest } from "next/server";

/** Teacher pages send signed-out visitors to the login page. The API still checks every request itself. */
export function proxy(request: NextRequest) {
  if (!request.cookies.has("sg_session")) {
    return NextResponse.redirect(new URL("/login", request.url));
  }
  return NextResponse.next();
}

export const config = {
  matcher: ["/admin/:path*", "/host/:path*", "/boards/:path*"],
};
