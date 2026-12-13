"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

type Me = { playerId: string; secret: string };

export default function PlayPage() {
  const { code } = useParams<{ code: string }>();
  const key = `sg-player-${code}`;
  const hub = useRef<HubConnection | null>(null);
  const [state, setState] = useState<RoomState | null>(null);
  const [me, setMe] = useState<Me | null>(null);
  const [name, setName] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [connected, setConnected] = useState(false);
  const [ended, setEnded] = useState(false);

  useEffect(() => {
    const conn = createHub(false);
    hub.current = conn;
    conn.on("state", (s: RoomState) => setState(s));
    conn.on("ended", (s: RoomState) => { setState(s); setEnded(true); localStorage.removeItem(key); });

    const rejoin = async () => {
      const saved = localStorage.getItem(key);
      if (!saved) return;
      const m = JSON.parse(saved) as Me;
      try {
        await conn.invoke("RejoinRoom", code, m.playerId, m.secret);
        setMe(m);
      } catch {
        localStorage.removeItem(key);
        setMe(null);
      }
    };
    conn.onreconnected(() => { rejoin(); });
    conn.start().then(() => { setConnected(true); return rejoin(); }).catch((e) => setError(hubErrorMessage(e)));
    return () => { conn.stop(); };
  }, [code, key]);

  async function join(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    try {
      const res = await hub.current!.invoke<Me & { code: string }>("JoinRoom", code, name);
      const m = { playerId: res.playerId, secret: res.secret };
      localStorage.setItem(key, JSON.stringify(m));
      setMe(m);
    } catch (err) {
      setError(hubErrorMessage(err));
    }
  }

  if (!me) {
    return (
      <div className="card" style={{ maxWidth: 420, margin: "40px auto" }}>
        <h2>Joining game <span className="room-code" style={{ fontSize: "1.6rem" }}>{code}</span></h2>
        <form className="stack" onSubmit={join}>
          <label htmlFor="name">Your name or team name</label>
          <input id="name" value={name} onChange={(e) => setName(e.target.value)} maxLength={24} autoFocus />
          {error && <p className="error" style={{ margin: 0 }}>{error}</p>}
          <button className="btn" disabled={!connected || !name.trim()}>Join</button>
        </form>
      </div>
    );
  }

  const player = state?.players.find((p) => p.id === me.playerId);
  if (ended) {
    const ranked = [...(state?.players ?? [])].sort((a, b) => b.score - a.score);
    const place = ranked.findIndex((p) => p.id === me.playerId) + 1;
    return (
      <div className="card stack" style={{ maxWidth: 420, margin: "40px auto", textAlign: "center" }}>
        <h1>Game over</h1>
        <p style={{ fontSize: "1.3rem" }}>You finished #{place} with <b>{player?.score ?? 0}</b> points.</p>
      </div>
    );
  }
  if (!state || !player) return <p className="muted">Connecting…</p>;

  const inQueue = state.buzzQueue.indexOf(me.playerId);
  const locked = state.lockedOut.includes(me.playerId);
  const canBuzz = state.phase === "clue" && !locked && inQueue < 0;

  let status = "Waiting for the next clue…";
  if (state.phase === "clue") status = locked ? "Locked out for this clue" : inQueue === 0 ? "You're up! Answer out loud." : inQueue > 0 ? `You're #${inQueue + 1} in line` : "Buzz in if you know it!";
  if (state.phase === "reveal") status = state.answeredBy === me.playerId ? "Correct! Points added." : "Answer revealed.";

  return (
    <div style={{ textAlign: "center", maxWidth: 520, margin: "0 auto" }}>
      <div className="row" style={{ justifyContent: "space-between" }}>
        <b>{player.name}</b>
        <span className="pill">{player.score} pts</span>
      </div>
      {state.current && state.phase !== "board" && (
        <div className="card" style={{ marginTop: 14 }}>
          <div className="muted" style={{ fontWeight: 700 }}>{state.current.category} · {state.current.points}</div>
          <div style={{ fontSize: "1.25rem", fontWeight: 800 }}>{state.current.prompt}</div>
          {state.current.answer && <div style={{ marginTop: 8 }}>Answer: <b>{state.current.answer}</b></div>}
        </div>
      )}
      <button className="buzzer" disabled={!canBuzz} onClick={() => hub.current?.invoke("Buzz", code, me.playerId, me.secret)}>
        BUZZ
      </button>
      <p style={{ fontSize: "1.2rem", fontWeight: 700 }}>{status}</p>
    </div>
  );
}
