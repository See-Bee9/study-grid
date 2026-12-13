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
      if (m.access === "allowed") setBoards(await api<BoardSummary[]>("/boards"));
    } catch (e) {
      setError(e instanceof ApiError && e.status === 401 ? "Your session expired. Please log in again." : String((e as Error).message));
    }
  }, []);

  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  if (error) return <p className="error">{error}</p>;
  if (!me) return <p className="muted">Loading…</p>;
  if (me.access !== "allowed") return <NoAccess me={me} />;
  const isTeacher = me.role === "teacher" || me.role === "admin";

  return (
    <div className="stack" style={{ gap: 20 }}>
      <div className="row" style={{ justifyContent: "space-between" }}>
        <h1 style={{ margin: 0 }}>{isTeacher ? "Game boards" : "Study boards"}</h1>
        <div className="row">
          {!isTeacher && <Link className="btn secondary" href="/join">Join a class game</Link>}
          {me.role === "admin" && <Link className="btn ghost" href="/admin">Teachers &amp; users</Link>}
          {isTeacher && <Link className="btn secondary" href="/boards/new">+ New board</Link>}
        </div>
      </div>
      {boards?.length === 0 && <p className="muted">{isTeacher ? "No boards yet. Create one to get started." : "Your teacher hasn't shared any boards yet."}</p>}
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
              {isTeacher && <Link className="btn small secondary" href={`/host/${b.id}`}>Run a class game</Link>}
              {(b.isMine || me.role === "admin") && <Link className="btn small ghost" href={`/boards/${b.id}`}>Edit</Link>}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

function NoAccess({ me }: { me: Me }) {
  const domains = me.allowedDomains.map((d) => `@${d}`).join(" or ");
  return (
    <div className="card" style={{ maxWidth: 480, margin: "40px auto" }}>
      <h2>School accounts only</h2>
      {me.access === "email_not_verified" ? (
        <p>Your school email address hasn&apos;t been verified yet. Check your school inbox for a verification email, then log in again.</p>
      ) : (
        <p>You signed in as <b>{me.email}</b>. Only {domains} accounts can use this site. Log out and sign in with your school account.</p>
      )}
      <a className="btn" href="/auth/logout">Log out</a>
    </div>
  );
}
