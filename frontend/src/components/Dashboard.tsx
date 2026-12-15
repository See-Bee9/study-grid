"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { api, ApiError, type BoardSummary, type Me } from "@/lib/api";
import { BRAND } from "@/lib/brand";

/**
 * Three columns. A part-filled last row is balanced: one card sits in the middle column, two take the
 * outer columns, so a short list doesn't hug the left edge.
 */
function lastRowSlot(i: number, n: number) {
  const rest = n % 3;
  if (rest === 0 || i < n - rest) return "";
  if (rest === 1) return "slot-mid";
  return i === n - 2 ? "slot-left" : "slot-right";
}

/** Home page. Students (no account) see only the join button; teachers manage and run their boards. */
export default function Dashboard({ signedIn }: { signedIn: boolean }) {
  const [me, setMe] = useState<Me | null>(null);
  const [boards, setBoards] = useState<BoardSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!signedIn) return;
    try {
      try { setMe(await api<Me>("/me")); }
      catch (e) {
        if (!(e instanceof ApiError && e.status === 401)) throw e;
        // Session ended (password reset or account turned off): clear the cookie via the logout route.
        // eslint-disable-next-line @next/next/no-location-assign-relative-destination
        window.location.href = "/logout";
        return;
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
          <h1>{BRAND.name}</h1>
          <p>{BRAND.tagline}</p>
          <Link className="btn" href="/join" style={{ fontSize: "1.1rem", padding: "14px 28px" }}>Join a class game</Link>
          <p className="muted" style={{ fontSize: ".85rem", marginTop: 16 }}>
            By using this site you agree to the <Link href="/terms">terms of use</Link>.
          </p>
        </section>
      )}
      {signedIn && <section className="boards-panel">
      <div className="row" style={{ justifyContent: "space-between" }}>
        <h2 style={{ margin: 0 }}>Game boards</h2>
        {isTeacher && <Link className="btn" href="/boards/new">+ New board</Link>}
      </div>
      {error && <p className="error">{error}</p>}
      {!boards && !error && <p className="muted">Loading…</p>}
      {boards?.length === 0 && <p className="muted">No boards yet. Create one to get started.</p>}
      <div className="cards boards-grid">
        {boards?.map((b, i) => (
          <div key={b.id} className={`card stack ${lastRowSlot(i, boards.length)}`} style={{ gap: 10 }}>
            <div>
              <h3 style={{ marginBottom: 4 }}>{b.title}</h3>
              <div className="row" style={{ gap: 6 }}>
                {b.subject && <span className="pill">{b.subject}</span>}
                {isTeacher && !b.isShared && <span className="pill">Private</span>}
                <span className="muted" style={{ fontSize: ".85rem" }}>{b.categories} categories{b.ownerName ? ` · ${b.ownerName}` : ""}</span>
              </div>
            </div>
            <div className="row">
              {isTeacher && <Link className="btn small" href={`/host/${b.id}`}>Run a class game</Link>}
              {(b.isMine || me?.role === "admin") && <Link className="btn small ghost" href={`/boards/${b.id}`}>Edit</Link>}
            </div>
          </div>
        ))}
      </div>
      </section>}
    </div>
  );
}
