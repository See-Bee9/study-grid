"use client";

import { useState } from "react";

export type OAuthParams = Partial<Record<
  "response_type" | "client_id" | "redirect_uri" | "code_challenge" | "code_challenge_method" | "state" | "scope" | "resource", string>>;

type Props = { params: OAuthParams; clientName: string; redirectHost: string; loopback: boolean; userName: string };

export default function ApproveForm({ params, clientName, redirectHost, loopback, userName }: Props) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function decide(approve: boolean) {
    setBusy(true);
    setError(null);
    const res = await fetch("/api/backend/oauth/authorize", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ params, approve }),
    });
    const data = await res.json().catch(() => ({}));
    if (res.ok && data.redirect) {
      // Leaving the site for the app's own address.
      window.location.href = data.redirect;
      return;
    }
    setError(res.status === 401 ? "Your sign-in ended. Reload the page and log in again." : data.error ?? "Something went wrong.");
    setBusy(false);
  }

  return (
    <div className="card narrow stack">
      <div className="eyebrow">Connect an app</div>
      <h2 style={{ margin: 0 }}>Let &ldquo;{clientName}&rdquo; use your Eagle Quest account?</h2>
      <p style={{ margin: 0 }}>Signed in as <b>{userName}</b>. If you allow it, this app can:</p>
      <ul style={{ margin: 0, paddingLeft: 20, lineHeight: 1.6 }}>
        <li>See, create, change and delete your boards</li>
        <li>Start and run live games as you, including showing clues and answers</li>
      </ul>
      <div className="card" style={{ padding: 14, background: loopback ? "#fef3c7" : "var(--bg)", borderColor: loopback ? "#fcd34d" : "var(--line)" }}>
        <div style={{ fontSize: ".85rem" }}>After you choose, you&apos;ll go to <b>{redirectHost}</b>.</div>
        {loopback && (
          <div style={{ fontSize: ".85rem", marginTop: 6 }}>
            This app runs on your own computer. Only allow it if you just started connecting it yourself.
          </div>
        )}
        <div className="muted" style={{ fontSize: ".8rem", marginTop: 6 }}>Only allow apps you started connecting yourself. The app named itself; Eagle Quest hasn&apos;t checked it.</div>
      </div>
      {error && <p className="error" style={{ margin: 0 }}>{error}</p>}
      <div className="row">
        <button className="btn" disabled={busy} onClick={() => decide(true)}>Allow</button>
        <button className="btn ghost" disabled={busy} onClick={() => decide(false)}>Cancel</button>
      </div>
      <p className="muted" style={{ fontSize: ".8rem", margin: 0 }}>You can disconnect it any time on your <a href="/account">account page</a>.</p>
    </div>
  );
}
