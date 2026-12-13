import Link from "next/link";
import { BRAND } from "@/lib/brand";
import { getUser } from "@/lib/auth0";
import Dashboard from "@/components/Dashboard";

export default async function Home() {
  const user = await getUser();
  if (user) return <Dashboard />;

  return (
    <section className="hero">
      <div className="brand-mark">SG</div>
      <h1>{BRAND.name}</h1>
      <p>{BRAND.tagline} Study solo, or play live with your class.</p>
      <div className="row" style={{ justifyContent: "center" }}>
        <a className="btn" href="/auth/login">Log in</a>
        <Link className="btn secondary" href="/join">I have a game code</Link>
      </div>
      <p className="muted" style={{ marginTop: 24, fontSize: ".95rem" }}>
        Sign in with your school account. By signing in you agree to the <Link href="/terms">terms of use</Link>.
      </p>
    </section>
  );
}
