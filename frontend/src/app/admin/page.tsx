"use client";

import { useCallback, useEffect, useState } from "react";
import { api } from "@/lib/api";

type Invite = { id: number; code: string; note?: string; maxUses: number; uses: number; expiresAt?: string; active: boolean; createdAt: string };
type User = { id: number; email?: string; name?: string; hasAccess: boolean; isAdmin: boolean; inviteCodeUsed?: string; lastSeenAt: string };

export default function AdminPage() {
  const [invites, setInvites] = useState<Invite[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState("");
  const [maxUses, setMaxUses] = useState(30);
  const [days, setDays] = useState(30);

  const load = useCallback(async () => {
    try {
      setInvites(await api<Invite[]>("/admin/invites"));
      setUsers(await api<User[]>("/admin/users"));
    } catch (e) { setError((e as Error).message); }
  }, []);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  async function create(e: React.FormEvent) {
    e.preventDefault();
    try {
      await api("/admin/invites", { method: "POST", body: { note, maxUses, expiresInDays: days } });
      setNote("");
      load();
    } catch (err) { setError((err as Error).message); }
  }

  const act = (p: Promise<unknown>) => p.then(load).catch((e) => setError(e.message));

  return (
    <div className="stack" style={{ gap: 20 }}>
      <h1>Invites &amp; users</h1>
      {error && <p className="error">{error}</p>}
      <div className="card stack">
        <h3>Create an invite code</h3>
        <form className="row" onSubmit={create} style={{ alignItems: "flex-end" }}>
          <div style={{ flex: 2, minWidth: 200 }}><label>Note</label><input value={note} onChange={(e) => setNote(e.target.value)} placeholder="3rd period science" /></div>
          <div style={{ width: 120 }}><label>Max uses (0 = ∞)</label><input type="number" value={maxUses} onChange={(e) => setMaxUses(Number(e.target.value))} /></div>
          <div style={{ width: 140 }}><label>Expires in days</label><input type="number" value={days} onChange={(e) => setDays(Number(e.target.value))} /></div>
          <button className="btn">Create</button>
        </form>
        <table>
          <thead><tr><th>Code</th><th>Note</th><th>Uses</th><th>Expires</th><th></th></tr></thead>
          <tbody>
            {invites.map((i) => (
              <tr key={i.id} style={{ opacity: i.active ? 1 : .5 }}>
                <td><code style={{ fontSize: "1.05rem" }}>{i.code}</code></td>
                <td>{i.note}</td>
                <td>{i.uses}{i.maxUses ? ` / ${i.maxUses}` : ""}</td>
                <td>{i.expiresAt ? new Date(i.expiresAt).toLocaleDateString() : "Never"}</td>
                <td>{i.active ? <button className="btn small ghost" onClick={() => act(api(`/admin/invites/${i.id}/deactivate`, { method: "POST" }))}>Deactivate</button> : "Inactive"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="card stack">
        <h3>Users</h3>
        <table>
          <thead><tr><th>User</th><th>Access</th><th>Invite used</th><th>Last seen</th><th></th></tr></thead>
          <tbody>
            {users.map((u) => (
              <tr key={u.id}>
                <td>{u.name} <span className="muted">{u.email}</span></td>
                <td>{u.isAdmin ? "Admin" : u.hasAccess ? "Yes" : "Pending"}</td>
                <td>{u.inviteCodeUsed ?? ""}</td>
                <td>{new Date(u.lastSeenAt).toLocaleString()}</td>
                <td>{!u.isAdmin && (
                  <button className="btn small ghost" onClick={() => act(api(`/admin/users/${u.id}/access`, { method: "POST", body: { hasAccess: !u.hasAccess } }))}>
                    {u.hasAccess ? "Revoke" : "Approve"}
                  </button>
                )}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
