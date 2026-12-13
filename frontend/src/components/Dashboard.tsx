"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { api, ApiError, type BoardSummary, type Me } from "@/lib/api";

export default function Dashboard() {
  const [me, setMe] = useState<Me | null>(null);
  const [boards, setBoards] = useState<BoardSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const m = await api<Me>("/me");
      setMe(m);
      if (m.hasAccess) setBoards(await api<BoardSummary[]>("/boards"));
    } catch (e) {
      setError(e instanceof ApiError && e.status === 401 ? "Your session expired. Please log in again." : String((e as Error).message));
    }
  }, []);

  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  if (error) return <p className="error">{error}</p>;
  if (!me) return <p className="muted">Loading…</p>;
  if (!me.hasAccess) return <RedeemInvite onDone={load} />;

  return (
    <div className="stack" style={{ gap: 20 }}>
      <div className="row" style={{ justifyContent: "space-between" }}>
        <h1 style={{ margin: 0 }}>Game boards</h1>
        <div className="row">
          {me.isAdmin && <Link className="btn ghost" href="/admin">Invites &amp; users</Link>}
          <Link className="btn secondary" href="/boards/new">+ New board</Link>
        </div>
      </div>
      {boards?.length === 0 && <p className="muted">No boards yet. Create one to get started.</p>}
      <div className="cards">
        {boards?.map((b) => (
          <div key={b.id} className="card stack" style={{ gap: 10 }}>
            <div>
              <h3 style={{ marginBottom: 4 }}>{b.title}</h3>
              <div className="row" style={{ gap: 6 }}>
                {b.subject && <span className="pill">{b.subject}</span>}
                {b.isShared && <span className="pill">Shared</span>}
                <span className="muted" style={{ fontSize: ".85rem" }}>{b.categories} categories{b.ownerName ? ` · ${b.ownerName}` : ""}</span>
              </div>
            </div>
            <div className="row">
              <Link className="btn small" href={`/study/${b.id}`}>Study solo</Link>
              <Link className="btn small secondary" href={`/host/${b.id}`}>Host for class</Link>
              {(b.isMine || me.isAdmin) && <Link className="btn small ghost" href={`/boards/${b.id}`}>Edit</Link>}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

function RedeemInvite({ onDone }: { onDone: () => void }) {
  const [code, setCode] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api("/me/redeem", { method: "POST", body: { code } });
      onDone();
    } catch (err) {
      setError(err instanceof ApiError && err.status === 429 ? "Too many tries. Wait a minute and try again." : (err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="card" style={{ maxWidth: 460, margin: "40px auto" }}>
      <h2>Enter your invite code</h2>
      <p className="muted">You&apos;re logged in, but your account hasn&apos;t been activated yet. Ask your teacher for an invite code.</p>
      <form onSubmit={submit} className="stack">
        <input value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder="e.g. 7KQ2MX9A" autoFocus />
        {error && <p className="error" style={{ margin: 0 }}>{error}</p>}
        <button className="btn" disabled={busy || !code.trim()}>Activate account</button>
      </form>
    </div>
  );
}
