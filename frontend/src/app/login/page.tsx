"use client";

import { useState } from "react";

export default function LoginPage() {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    const res = await fetch("/api/session", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ username, password }),
    });
    // Full page load so the header (a server component) picks up the new session.
    if (res.ok) { window.location.href = safeNext(); return; }
    setError((await res.json().catch(() => ({}))).error ?? "Sign-in failed. Try again.");
    setBusy(false);
  }

  return (
    <div className="card narrow">
      <div className="eyebrow">Teachers</div>
      <h2 style={{ marginTop: 6 }}>Log in</h2>
      <p className="muted">Students don&apos;t need an account. To play, use <a href="/join">Join a class game</a>.</p>
      <form className="stack" onSubmit={submit}>
        <div>
          <label htmlFor="username">Username</label>
          <input id="username" value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" autoFocus />
        </div>
        <div>
          <label htmlFor="password">Password</label>
          <input id="password" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" />
        </div>
        {error && <p className="error" style={{ margin: 0 }}>{error}</p>}
        <button className="btn block" disabled={busy || !username.trim() || !password}>Log in</button>
      </form>
      <p className="muted" style={{ fontSize: ".85rem", marginBottom: 0 }}>Forgot your password? Ask the site admin for a reset link.</p>
    </div>
  );
}

/** Where to go after logging in: the page that sent us here, if it's on this site. */
function safeNext(): string {
  const next = new URLSearchParams(window.location.search).get("next");
  return next && next.startsWith("/") && !next.startsWith("//") && !next.startsWith("/\\") ? next : "/";
}
