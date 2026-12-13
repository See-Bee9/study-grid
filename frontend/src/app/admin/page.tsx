"use client";

import { useCallback, useEffect, useState } from "react";
import { api } from "@/lib/api";

type Teacher = { id: number; email: string; addedBy?: string; createdAt: string };
type User = { id: number; email?: string; name?: string; role: string; lastSeenAt: string };

export default function AdminPage() {
  const [teachers, setTeachers] = useState<Teacher[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [email, setEmail] = useState("");

  const load = useCallback(async () => {
    try {
      setTeachers(await api<Teacher[]>("/admin/teachers"));
      setUsers(await api<User[]>("/admin/users"));
    } catch (e) { setError((e as Error).message); }
  }, []);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  async function add(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    try {
      await api("/admin/teachers", { method: "POST", body: { email } });
      setEmail("");
      load();
    } catch (err) { setError((err as Error).message); }
  }

  async function remove(t: Teacher) {
    if (!confirm(`Remove ${t.email} from the teacher list?`)) return;
    await api(`/admin/teachers/${t.id}`, { method: "DELETE" }).then(load).catch((e) => setError(e.message));
  }

  return (
    <div className="stack" style={{ gap: 20 }}>
      <h1>Teachers &amp; users</h1>
      {error && <p className="error">{error}</p>}
      <div className="card stack">
        <h3>Teacher list</h3>
        <p className="muted" style={{ margin: 0 }}>Teachers can create boards and run class games. Everyone else with a school account is a student.</p>
        <form className="row" onSubmit={add}>
          <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="Teacher's school email" style={{ maxWidth: 320 }} />
          <button className="btn" disabled={!email.trim()}>Add teacher</button>
        </form>
        <table>
          <thead><tr><th>Email</th><th>Added by</th><th></th></tr></thead>
          <tbody>
            {teachers.map((t) => (
              <tr key={t.id}>
                <td>{t.email}</td>
                <td className="muted">{t.addedBy}</td>
                <td><button className="btn small ghost" onClick={() => remove(t)}>Remove</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="card stack">
        <h3>People who have signed in</h3>
        <table>
          <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Last seen</th></tr></thead>
          <tbody>
            {users.map((u) => (
              <tr key={u.id}>
                <td>{u.name}</td>
                <td className="muted">{u.email}</td>
                <td>{u.role}</td>
                <td>{new Date(u.lastSeenAt).toLocaleString()}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
