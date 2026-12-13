"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";

type InviteInfo = { kind: "create" | "reset"; role: "teacher" | "admin"; username?: string; displayName?: string };

/** Landing page for an invite link the site admin emailed: create an account, or choose a new password. */
export default function InvitePage() {
  const { token } = useParams<{ token: string }>();
  const [info, setInfo] = useState<InviteInfo | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [dead, setDead] = useState(false);
  const [displayName, setDisplayName] = useState("");
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    fetch(`/api/session/invite/${encodeURIComponent(token)}`, { cache: "no-store" }).then(async (res) => {
      const data = await res.json().catch(() => ({}));
      if (res.ok) setInfo(data); else { setDead(true); setError(data.error ?? "This link doesn't work."); }
    });
  }, [token]);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (password !== confirm) { setError("The two passwords don't match."); return; }
    setBusy(true);
    setError(null);
    const res = await fetch(`/api/session/invite/${encodeURIComponent(token)}`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ username, displayName, password }),
    });
    // Full page load so the header (a server component) picks up the new session.
    // eslint-disable-next-line @next/next/no-location-assign-relative-destination
    if (res.ok) { window.location.href = "/"; return; }
    setError((await res.json().catch(() => ({}))).error ?? "That didn't work. Try again.");
    setBusy(false);
  }

  if (dead) {
    return (
      <div className="card narrow">
        <h2>Link not valid</h2>
        <p className="muted">{error}</p>
        <Link className="btn ghost" href="/login">Go to log in</Link>
      </div>
    );
  }
  if (!info) return <p className="muted">Checking your link…</p>;

  const reset = info.kind === "reset";
  return (
    <div className="card narrow">
      <div className="eyebrow">{reset ? "Password reset" : info.role === "admin" ? "Site admin" : "Teacher invite"}</div>
      <h2 style={{ marginTop: 6 }}>{reset ? `New password for ${info.displayName}` : "Create your account"}</h2>
      <p className="muted">
        {reset ? <>Your username is <b>{info.username}</b>. Choose a new password; this link works once.</>
          : "Choose a username and password. This link works once, so keep your password somewhere safe."}
      </p>
      <form className="stack" onSubmit={submit}>
        {!reset && (
          <>
            <div>
              <label htmlFor="displayName">Name students will see</label>
              <input id="displayName" value={displayName} onChange={(e) => setDisplayName(e.target.value)} placeholder="Mrs. Smith" maxLength={40} autoFocus />
            </div>
            <div>
              <label htmlFor="username">Username</label>
              <input id="username" value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" maxLength={40} />
            </div>
          </>
        )}
        <div>
          <label htmlFor="password">Password (at least 10 characters)</label>
          <input id="password" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="new-password" autoFocus={reset} />
        </div>
        <div>
          <label htmlFor="confirm">Type it again</label>
          <input id="confirm" type="password" value={confirm} onChange={(e) => setConfirm(e.target.value)} autoComplete="new-password" />
        </div>
        {error && <p className="error" style={{ margin: 0 }}>{error}</p>}
        <button className="btn block" disabled={busy || password.length < 10 || (!reset && (!username.trim() || !displayName.trim()))}>
          {reset ? "Save new password" : "Create account"}
        </button>
      </form>
    </div>
  );
}
