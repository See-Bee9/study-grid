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
          <div className="topbar-inner">
          <Link href="/" className="brand">
            <span className="brand-mark">EQ</span>
            {BRAND.name}
          </Link>
          <nav className="user">
            <Link href="/join">Join a game</Link>
            <Link href="/about">About</Link>
            {user ? (
              <>
                {user.role === "admin" && <Link href="/admin">Admin</Link>}
                <Link href="/account" className="account" title="Your account and AI connections">
                  <span className="avatar">{user.name.replace(/^(mrs?|ms|dr|mx)\.?\s+/i, "").charAt(0).toUpperCase()}</span>{user.name}
                </Link>
                <a href="/logout">Log out</a>
              </>
            ) : (
              <Link href="/login">Teacher login</Link>
            )}
          </nav>
          </div>
        </header>
        <main>{children}</main>
        <footer className="footer">
          <Link href="/terms">Terms of use</Link>
          <a href="https://github.com/See-Bee9/study-grid">Source code</a>
          <span>A free study tool for the school. Not affiliated with any TV game show.</span>
        </footer>
      </body>
    </html>
  );
}
