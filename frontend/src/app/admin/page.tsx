"use client";

import { useCallback, useEffect, useState } from "react";
import { api } from "@/lib/api";

type Invite = {
  id: number; note?: string; role: string; kind: "create" | "reset"; forName?: string;
  createdAt: string; expiresAt: string; usedAt?: string; status: "open" | "used" | "expired" | "cancelled";
};
type User = { id: number; username: string; displayName: string; role: string; disabled: boolean; locked: boolean; lastSeenAt?: string };
type NewLink = { link: string; expiresAt: string; label: string };

/** Site admin: make invite links to email to teachers, and manage teacher accounts. */
export default function AdminPage() {
  const [invites, setInvites] = useState<Invite[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState("");
  const [asAdmin, setAsAdmin] = useState(false);
  const [newLink, setNewLink] = useState<NewLink | null>(null);
  const [copied, setCopied] = useState(false);

  const load = useCallback(async () => {
    try {
      setInvites(await api<Invite[]>("/admin/invites"));
      setUsers(await api<User[]>("/admin/users"));
    } catch (e) { setError((e as Error).message); }
  }, []);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  const run = (fn: () => Promise<unknown>) => { setError(null); fn().then(load).catch((e) => setError(e.message)); };

  function createInvite(e: React.FormEvent) {
    e.preventDefault();
    run(async () => {
      const r = await api<{ link: string; expiresAt: string }>("/admin/invites", { method: "POST", body: { note, admin: asAdmin } });
      setNewLink({ ...r, label: note.trim() || (asAdmin ? "a new admin" : "a new teacher") });
      setCopied(false);
      setNote("");
      setAsAdmin(false);
    });
  }

  function resetLink(u: User) {
    run(async () => {
      const r = await api<{ link: string; expiresAt: string }>(`/admin/users/${u.id}/reset`, { method: "POST" });
      setNewLink({ ...r, label: `${u.displayName}'s password reset` });
      setCopied(false);
    });
  }

  async function copy() {
    if (!newLink) return;
    await navigator.clipboard.writeText(newLink.link).catch(() => {});
    setCopied(true);
  }

  return (
    <div className="stack" style={{ gap: 20 }}>
      <div>
        <div className="eyebrow">Site admin</div>
        <h1 style={{ marginTop: 4 }}>Teachers &amp; invites</h1>
      </div>
      {error && <p className="error">{error}</p>}

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Invite a teacher</h3>
        <p className="muted" style={{ margin: 0 }}>Make a link, copy it into an email to the teacher, and they create their own account. Each link works once and expires after 7 days.</p>
        <form className="row" onSubmit={createInvite}>
          <input value={note} onChange={(e) => setNote(e.target.value)} placeholder="Who it's for (only you see this)" style={{ maxWidth: 320 }} maxLength={80} />
          <label className="row" style={{ gap: 6, margin: 0, fontSize: ".85rem" }}>
            <input type="checkbox" checked={asAdmin} onChange={(e) => setAsAdmin(e.target.checked)} style={{ width: "auto" }} /> Site admin
          </label>
          <button className="btn">Create invite link</button>
        </form>
        {newLink && (
          <div className="card" style={{ background: "var(--blue-soft)", borderColor: "#bfdbfe", padding: 16 }}>
            <div style={{ fontWeight: 700, marginBottom: 6 }}>Link for {newLink.label}</div>
            <div className="row">
              <input readOnly value={newLink.link} onFocus={(e) => e.currentTarget.select()} style={{ flex: 1, minWidth: 260, fontFamily: "monospace", fontSize: ".85rem" }} />
              <button className="btn" type="button" onClick={copy}>{copied ? "Copied" : "Copy link"}</button>
            </div>
            <div className="muted" style={{ fontSize: ".8rem", marginTop: 6 }}>
              This is the only time the link is shown. Expires {new Date(newLink.expiresAt).toLocaleDateString()}.
            </div>
          </div>
        )}
        {invites.length > 0 && (
          <table>
            <thead><tr><th>For</th><th>Type</th><th>Status</th><th>Expires</th><th></th></tr></thead>
            <tbody>
              {invites.map((i) => (
                <tr key={i.id}>
                  <td>{i.note ?? <span className="muted">(no note)</span>}</td>
                  <td>{i.kind === "reset" ? "Password reset" : i.role === "admin" ? "New admin" : "New teacher"}</td>
                  <td>{i.status}</td>
                  <td className="muted">{new Date(i.expiresAt).toLocaleDateString()}</td>
                  <td>{i.status === "open" && <button className="btn small ghost" onClick={() => run(() => api(`/admin/invites/${i.id}`, { method: "DELETE" }))}>Cancel</button>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Accounts</h3>
        <table>
          <thead><tr><th>Name</th><th>Username</th><th>Role</th><th>Last sign-in</th><th></th></tr></thead>
          <tbody>
            {users.map((u) => (
              <tr key={u.id} style={u.disabled ? { opacity: 0.5 } : undefined}>
                <td>{u.displayName}{u.locked && <span className="pill" style={{ marginLeft: 6 }}>Locked</span>}</td>
                <td className="muted">{u.username}</td>
                <td>{u.role}</td>
                <td className="muted">{u.lastSeenAt ? new Date(u.lastSeenAt).toLocaleString() : "never"}</td>
                <td>
                  <div className="row" style={{ gap: 6, justifyContent: "flex-end" }}>
                    {!u.disabled && <button className="btn small ghost" onClick={() => resetLink(u)}>Reset link</button>}
                    {u.disabled
                      ? <button className="btn small ghost" onClick={() => run(() => api(`/admin/users/${u.id}/enable`, { method: "POST" }))}>Turn on</button>
                      : <button className="btn small ghost" onClick={() => run(() => api(`/admin/users/${u.id}/disable`, { method: "POST" }))}>Turn off</button>}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
