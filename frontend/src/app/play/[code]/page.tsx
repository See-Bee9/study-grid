"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

export default function PlayPage() {
  const { code } = useParams<{ code: string }>();
  const hub = useRef<HubConnection | null>(null);
  const [state, setState] = useState<RoomState | null>(null);
  const [playerId, setPlayerId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [signedOut, setSignedOut] = useState(false);
  const [ended, setEnded] = useState(false);

  useEffect(() => {
    let cancelled = false;
    const conn = createHub(true);
    hub.current = conn;
    conn.on("state", (s: RoomState) => setState(s));
    conn.on("ended", (s: RoomState) => { setState(s); setEnded(true); });

    const join = async () => {
      const res = await conn.invoke<{ playerId: string }>("JoinRoom", code);
      if (!cancelled) setPlayerId(res.playerId);
    };
    conn.onreconnected(() => { join().catch((e) => setError(hubErrorMessage(e))); });

    // Start on the next tick so React dev mode's double mount doesn't stop a connection mid-negotiation.
    const timer = setTimeout(async () => {
      const token = await fetch("/api/token", { cache: "no-store" });
      if (cancelled) return;
      if (token.status === 401) { setSignedOut(true); return; }
      try {
        await conn.start();
        await join();
      } catch (e) {
        if (!cancelled) setError(hubErrorMessage(e));
      }
    }, 0);
    return () => { cancelled = true; clearTimeout(timer); conn.stop(); };
  }, [code]);

  useEffect(() => {
    // Space bar buzzes, so students don't have to find the button.
    const onKey = (e: KeyboardEvent) => {
      if (e.code === "Space" && (e.target as HTMLElement).tagName !== "INPUT") {
        e.preventDefault();
        hub.current?.invoke("Buzz", code).catch(() => {});
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [code]);

  if (signedOut) {
    return (
      <div className="card" style={{ maxWidth: 420, margin: "40px auto" }}>
        <h2>Sign in to join</h2>
        <p className="muted">Use your school account to join game <b>{code}</b>.</p>
        <a className="btn" href={`/auth/login?returnTo=${encodeURIComponent(`/play/${code}`)}`}>Log in</a>
      </div>
    );
  }
  if (error) {
    return (
      <div className="card" style={{ maxWidth: 420, margin: "40px auto" }}>
        <p className="error">{error}</p>
        <a className="btn ghost" href="/join">Try another code</a>
      </div>
    );
  }

  const player = state?.players.find((p) => p.id === playerId);
  if (ended) {
    const ranked = [...(state?.players ?? [])].sort((a, b) => b.score - a.score);
    const place = ranked.findIndex((p) => p.id === playerId) + 1;
    return (
      <div className="card stack" style={{ maxWidth: 420, margin: "40px auto", textAlign: "center" }}>
        <h1>Game over</h1>
        <p style={{ fontSize: "1.3rem" }}>You finished #{place} with <b>{player?.score ?? 0}</b> points.</p>
      </div>
    );
  }
  if (!state || !player) return <p className="muted">Joining game {code}…</p>;

  const inQueue = state.buzzQueue.indexOf(player.id);
  const locked = state.lockedOut.includes(player.id);
  const canBuzz = state.phase === "clue" && !locked && inQueue < 0;

  let status = "Waiting for the next clue…";
  if (state.phase === "clue") status = locked ? "Locked out for this clue" : inQueue === 0 ? "You're up! Answer out loud." : inQueue > 0 ? `You're #${inQueue + 1} in line` : "Buzz in if you know it! (space bar works too)";
  if (state.phase === "reveal") status = state.answeredBy === player.id ? "Correct! Points added." : "Answer revealed.";

  return (
    <div style={{ textAlign: "center", maxWidth: 620, margin: "0 auto" }}>
      <div className="row" style={{ justifyContent: "space-between" }}>
        <b>{player.name}</b>
        <span className="pill">{player.score} pts</span>
      </div>
      {state.current && state.phase !== "board" && (
        <div className="card" style={{ marginTop: 14 }}>
          <div className="muted" style={{ fontWeight: 700 }}>{state.current.category} · {state.current.points}</div>
          <div style={{ fontSize: "1.4rem", fontWeight: 800 }}>{state.current.prompt}</div>
          {state.current.answer && <div style={{ marginTop: 8 }}>Answer: <b>{state.current.answer}</b></div>}
        </div>
      )}
      <button className="buzzer" disabled={!canBuzz} onClick={() => hub.current?.invoke("Buzz", code)}>
        BUZZ
      </button>
      <p style={{ fontSize: "1.2rem", fontWeight: 700 }}>{status}</p>
    </div>
  );
}
