"use client";

import { useCallback, useEffect, useState } from "react";
import { api } from "@/lib/api";

type Token = { id: number; name: string; prefix: string; createdAt: string; expiresAt?: string; lastUsedAt?: string; expired: boolean };
type App = { id: number; name: string; createdAt: string; lastUsedAt?: string };
type Account = { mcpUrl: string; tokens: Token[]; apps: App[] };

const when = (s?: string) => (s ? new Date(s).toLocaleDateString() : "never");

/** A teacher's own settings: connect AI assistants (MCP) with sign-in or a personal access token. */
export default function AccountPage() {
  const [account, setAccount] = useState<Account | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [name, setName] = useState("");
  const [days, setDays] = useState("90");
  const [newToken, setNewToken] = useState<{ name: string; token: string } | null>(null);
  const [copied, setCopied] = useState<string | null>(null);

  const load = useCallback(async () => {
    try { setAccount(await api<Account>("/account")); } catch (e) { setError((e as Error).message); }
  }, []);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  const run = (fn: () => Promise<unknown>) => { setError(null); fn().then(load).catch((e) => setError(e.message)); };

  async function copy(text: string, what: string) {
    await navigator.clipboard.writeText(text).catch(() => {});
    setCopied(what);
  }

  function createToken(e: React.FormEvent) {
    e.preventDefault();
    run(async () => {
      const r = await api<{ name: string; token: string }>("/account/tokens", { method: "POST", body: { name, days: days ? Number(days) : null } });
      setNewToken(r);
      setCopied(null);
      setName("");
    });
  }

  if (!account) return error ? <p className="error">{error}</p> : <p className="muted">Loading…</p>;

  return (
    <div className="stack" style={{ gap: 20 }}>
      <div>
        <div className="eyebrow">Your account</div>
        <h1 style={{ marginTop: 4 }}>Connect an AI assistant</h1>
        <p className="muted" style={{ margin: 0 }}>
          Assistants like Claude can build boards from your notes, import questions, and help run a live game for you.
        </p>
      </div>
      {error && <p className="error">{error}</p>}

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Claude (recommended)</h3>
        <ol style={{ margin: 0, paddingLeft: 20, lineHeight: 1.7 }}>
          <li>In Claude, open <b>Settings → Connectors</b> and choose <b>Add custom connector</b>.</li>
          <li>Name it <b>Eagle Quest</b> and paste this address:</li>
        </ol>
        <div className="row">
          <input readOnly value={account.mcpUrl} style={{ maxWidth: 420, fontFamily: "monospace" }} onFocus={(e) => e.target.select()} />
          <button className="btn small" type="button" onClick={() => copy(account.mcpUrl, "url")}>{copied === "url" ? "Copied" : "Copy"}</button>
        </div>
        <p className="muted" style={{ margin: 0 }}>Press <b>Connect</b>. You&apos;ll log in here and choose <b>Allow</b>. No key to copy.</p>
      </div>

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Connected apps</h3>
        {account.apps.length === 0 ? <p className="muted" style={{ margin: 0 }}>None yet.</p> : (
          <table>
            <thead><tr><th>App</th><th>Connected</th><th>Last used</th><th></th></tr></thead>
            <tbody>
              {account.apps.map((a) => (
                <tr key={a.id}>
                  <td>{a.name}</td>
                  <td className="muted">{when(a.createdAt)}</td>
                  <td className="muted">{when(a.lastUsedAt)}</td>
                  <td><button className="btn small ghost" onClick={() => run(() => api(`/account/apps/${a.id}`, { method: "DELETE" }))}>Disconnect</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Personal access tokens</h3>
        <p className="muted" style={{ margin: 0 }}>
          For tools that ask for a key instead of a sign-in, like Claude Code. A token acts as you, so keep it private.
          Resetting your password turns off all of your tokens.
        </p>
        <form className="row" onSubmit={createToken}>
          <input value={name} onChange={(e) => setName(e.target.value)} placeholder="What it's for, e.g. Claude Code" maxLength={60} style={{ maxWidth: 280 }} />
          <select value={days} onChange={(e) => setDays(e.target.value)} style={{ width: "auto" }}>
            <option value="30">30 days</option>
            <option value="90">90 days</option>
            <option value="365">1 year</option>
            <option value="">No end date</option>
          </select>
          <button className="btn" disabled={!name.trim()}>Create token</button>
        </form>
        {newToken && (
          <div className="card" style={{ background: "var(--blue-soft)", borderColor: "#bfdbfe", padding: 16 }}>
            <div style={{ fontWeight: 700, marginBottom: 6 }}>Token for {newToken.name}. Copy it now; it won&apos;t be shown again.</div>
            <div className="row">
              <input readOnly value={newToken.token} style={{ flex: 1, fontFamily: "monospace" }} onFocus={(e) => e.target.select()} />
              <button className="btn" type="button" onClick={() => copy(newToken.token, "token")}>{copied === "token" ? "Copied" : "Copy token"}</button>
            </div>
            <div className="muted" style={{ fontSize: ".8rem", marginTop: 8 }}>
              Claude Code: <code>claude mcp add --transport http study-grid {account.mcpUrl} --header &quot;Authorization: Bearer YOUR_TOKEN&quot;</code>
            </div>
          </div>
        )}
        {account.tokens.length > 0 && (
          <table>
            <thead><tr><th>Name</th><th>Starts with</th><th>Expires</th><th>Last used</th><th></th></tr></thead>
            <tbody>
              {account.tokens.map((t) => (
                <tr key={t.id}>
                  <td>{t.name}{t.expired && <span className="pill" style={{ marginLeft: 6 }}>Expired</span>}</td>
                  <td className="muted" style={{ fontFamily: "monospace" }}>{t.prefix}…</td>
                  <td className="muted">{t.expiresAt ? when(t.expiresAt) : "no end date"}</td>
                  <td className="muted">{when(t.lastUsedAt)}</td>
                  <td><button className="btn small ghost" onClick={() => run(() => api(`/account/tokens/${t.id}`, { method: "DELETE" }))}>Delete</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
