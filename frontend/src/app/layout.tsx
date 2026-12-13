import type { Metadata } from "next";
import Link from "next/link";
import { Inter } from "next/font/google";
import "./globals.css";
import { BRAND } from "@/lib/brand";
import { getUser } from "@/lib/session";
import ClientLogger from "@/components/ClientLogger";

const inter = Inter({ subsets: ["latin"], variable: "--font-inter" });

export const metadata: Metadata = {
  title: BRAND.name,
  description: BRAND.tagline,
};

export default async function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  const user = await getUser();
  return (
    <html lang="en" className={inter.variable}>
      <body>
        <ClientLogger />
        <header className="topbar">
          <Link href="/" className="brand">
            <span className="brand-mark">SG</span>
            {BRAND.name}
          </Link>
          <nav className="user">
            <Link href="/join">Join a game</Link>
            {user ? (
              <>
                {user.role === "admin" && <Link href="/admin">Admin</Link>}
                <Link href="/account">{user.name}</Link>
                <a href="/logout">Log out</a>
              </>
            ) : (
              <Link href="/login">Teacher login</Link>
            )}
          </nav>
        </header>
        <main>{children}</main>
        <footer className="footer">
          <Link href="/terms">Terms of use</Link>
          <span>A free study tool for the school. Not affiliated with any TV game show.</span>
        </footer>
      </body>
    </html>
  );
}
