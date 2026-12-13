import { redirect } from "next/navigation";
import { cookies } from "next/headers";
import { authEnabled, DEV_COOKIE } from "@/lib/auth0";

export default function DevLogin() {
  if (authEnabled) redirect("/auth/login");

  async function login(form: FormData) {
    "use server";
    const email = String(form.get("email") ?? "").trim().toLowerCase();
    if (!email) return;
    (await cookies()).set(DEV_COOKIE, email, { httpOnly: true, sameSite: "lax", path: "/" });
    redirect("/");
  }

  return (
    <div className="card" style={{ maxWidth: 420, margin: "40px auto" }}>
      <h2>Developer login</h2>
      <p className="muted">Auth0 isn&apos;t configured, so this local-only login is active. Try <code>teacher@example.edu</code> (teacher), any other <code>@example.edu</code> address (student), <code>admin@example.com</code> (admin), or any other address to see the refusal.</p>
      <form action={login} className="stack">
        <input name="email" type="email" placeholder="you@example.com" required />
        <button className="btn" type="submit">Log in</button>
      </form>
    </div>
  );
}
