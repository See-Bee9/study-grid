"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { api, ApiError, type BoardSummary, type Me } from "@/lib/api";
import { BRAND } from "@/lib/brand";

/** Home page. Students (no account) see the join button and shared boards to study; teachers also manage boards. */
export default function Dashboard({ signedIn }: { signedIn: boolean }) {
  const [me, setMe] = useState<Me | null>(null);
  const [boards, setBoards] = useState<BoardSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      if (signedIn) {
        try { setMe(await api<Me>("/me")); }
        catch (e) {
          if (!(e instanceof ApiError && e.status === 401)) throw e;
          // Session ended (password reset or account turned off): clear the cookie via the logout route.
          // eslint-disable-next-line @next/next/no-location-assign-relative-destination
          window.location.href = "/logout";
          return;
        }
      }
      setBoards(await api<BoardSummary[]>("/boards"));
    } catch (e) {
      setError((e as Error).message);
    }
  }, [signedIn]);

  // eslint-disable-next-line react-hooks/set-state-in-effect -- initial data load
  useEffect(() => { load(); }, [load]);

  const isTeacher = !!me;

  return (
    <div className="stack" style={{ gap: 24 }}>
      {!signedIn && (
        <section className="hero" style={{ paddingBottom: 16 }}>
          <div className="brand-mark">SG</div>
          <h1>{BRAND.name}</h1>
          <p>{BRAND.tagline}</p>
          <Link className="btn" href="/join" style={{ fontSize: "1.1rem", padding: "14px 28px" }}>Join a class game</Link>
        </section>
      )}

      <div className="row" style={{ justifyContent: "space-between" }}>
        <h2 style={{ margin: 0 }}>{isTeacher ? "Game boards" : "Study on your own"}</h2>
        {isTeacher && <Link className="btn" href="/boards/new">+ New board</Link>}
      </div>
      {error && <p className="error">{error}</p>}
      {!boards && !error && <p className="muted">Loading…</p>}
      {boards?.length === 0 && <p className="muted">{isTeacher ? "No boards yet. Create one to get started." : "No boards have been shared yet."}</p>}
      <div className="cards">
        {boards?.map((b) => (
          <div key={b.id} className="card stack" style={{ gap: 10 }}>
            <div>
              <h3 style={{ marginBottom: 4 }}>{b.title}</h3>
              <div className="row" style={{ gap: 6 }}>
                {b.subject && <span className="pill">{b.subject}</span>}
                {isTeacher && !b.isShared && <span className="pill">Private</span>}
                <span className="muted" style={{ fontSize: ".85rem" }}>{b.categories} categories{b.ownerName ? ` · ${b.ownerName}` : ""}</span>
              </div>
            </div>
            <div className="row">
              <Link className="btn small" href={`/study/${b.id}`}>Study solo</Link>
              {isTeacher && <Link className="btn small secondary" href={`/host/${b.id}`}>Run a class game</Link>}
              {(b.isMine || me?.role === "admin") && <Link className="btn small ghost" href={`/boards/${b.id}`}>Edit</Link>}
            </div>
          </div>
        ))}
      </div>
      {!signedIn && (
        <p className="muted" style={{ fontSize: ".9rem" }}>
          Teachers: <Link href="/login">log in</Link> to make boards and run class games. By using this site you agree to the <Link href="/terms">terms of use</Link>.
        </p>
      )}
    </div>
  );
}
