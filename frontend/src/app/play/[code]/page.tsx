"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

type Lobby = { code: string; boardTitle: string; roster: { name: string; taken: boolean }[] | null };
type Joined = { playerId: string; key: string; name: string };

export default function PlayPage() {
  const { code } = useParams<{ code: string }>();
  const hub = useRef<HubConnection | null>(null);
  const [state, setState] = useState<RoomState | null>(null);
  const [lobby, setLobby] = useState<Lobby | null>(null);
  const [playerId, setPlayerId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [fatal, setFatal] = useState<string | null>(null);
  const [ended, setEnded] = useState(false);
  const [name, setName] = useState("");
  const storageKey = `sg-player-${code.toUpperCase()}`;

  useEffect(() => {
    let cancelled = false;
    const conn = createHub(false);
    hub.current = conn;
    conn.on("state", (s: RoomState) => setState(s));
    conn.on("ended", (s: RoomState) => { setState(s); setEnded(true); localStorage.removeItem(storageKey); });

    // Rejoin with the key this browser kept from its first join (after a refresh or a dropped connection).
    const rejoin = async () => {
      const key = localStorage.getItem(storageKey);
      if (!key) return false;
      try {
        const res = await conn.invoke<Joined>("JoinRoom", code, null, key);
        if (!cancelled) setPlayerId(res.playerId);
        return true;
      } catch {
        localStorage.removeItem(storageKey); // the teacher removed this player; pick a name again
        return false;
      }
    };
    conn.onreconnected(() => { rejoin(); });

    // Start on the next tick so React dev mode's double mount doesn't stop a connection mid-negotiation.
    const timer = setTimeout(async () => {
      try {
        await conn.start();
        if (await rejoin()) return;
        const l = await conn.invoke<Lobby>("PeekRoom", code);
        if (!cancelled) setLobby(l);
      } catch (e) {
        if (!cancelled) setFatal(hubErrorMessage(e));
      }
    }, 0);
    return () => { cancelled = true; clearTimeout(timer); conn.stop(); };
  }, [code, storageKey]);

  async function join(chosen: string) {
    setError(null);
    try {
      const res = await hub.current!.invoke<Joined>("JoinRoom", code, chosen, null);
      localStorage.setItem(storageKey, res.key);
      setPlayerId(res.playerId);
    } catch (e) {
      setError(hubErrorMessage(e));
      hub.current?.invoke<Lobby>("PeekRoom", code).then(setLobby).catch(() => {});
    }
  }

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

  if (fatal) {
    return (
      <div className="card narrow">
        <p className="error">{fatal}</p>
        <a className="btn ghost" href="/join">Try another code</a>
      </div>
    );
  }

  if (!playerId) {
    if (!lobby) return <p className="muted">Finding game {code}…</p>;
    return (
      <div className="card narrow">
        <div className="eyebrow">Game {lobby.code}</div>
        <h2 style={{ marginTop: 6 }}>{lobby.boardTitle}</h2>
        {lobby.roster ? (
          <>
            <p className="muted">Tap your name.</p>
            <div className="row" style={{ gap: 8 }}>
              {lobby.roster.map((r) => (
                <button key={r.name} className="btn secondary" disabled={r.taken} onClick={() => join(r.name)}>{r.name}</button>
              ))}
            </div>
            <p className="muted" style={{ fontSize: ".85rem", marginBottom: 0 }}>Name greyed out but it&apos;s you? Ask your teacher to remove it, then pick it again.</p>
          </>
        ) : (
          <form className="stack" onSubmit={(e) => { e.preventDefault(); if (name.trim()) join(name); }}>
            <div>
              <label htmlFor="name">Your name (first name and last initial)</label>
              <input id="name" value={name} onChange={(e) => setName(e.target.value)} placeholder="Sam R." maxLength={24} autoFocus autoComplete="off" />
            </div>
            <button className="btn block" disabled={!name.trim()}>Join game</button>
          </form>
        )}
        {error && <p className="error" style={{ marginBottom: 0 }}>{error}</p>}
      </div>
    );
  }

  const player = state?.players.find((p) => p.id === playerId);
  if (ended) {
    const ranked = [...(state?.players ?? [])].sort((a, b) => b.score - a.score);
    const place = ranked.findIndex((p) => p.id === playerId) + 1;
    return (
      <div className="card narrow stack" style={{ textAlign: "center" }}>
        <h1>Game over</h1>
        <p style={{ fontSize: "1.3rem" }}>You finished #{place} with <b>{player?.score ?? 0}</b> points.</p>
      </div>
    );
  }
  if (!state || !player) {
    if (state && !player) {
      return (
        <div className="card narrow">
          <p>Your teacher removed you from this game.</p>
          <button className="btn" onClick={() => { localStorage.removeItem(storageKey); window.location.reload(); }}>Pick a name again</button>
        </div>
      );
    }
    return <p className="muted">Joining game {code}…</p>;
  }

  const inQueue = state.buzzQueue.indexOf(player.id);
  const locked = state.lockedOut.includes(player.id);
  const canBuzz = state.phase === "clue" && !locked && inQueue < 0;

  // The buzzer shows its state in its own face, like the mockups: ready, first, in line, or locked.
  let face = { cls: "locked", big: "Locked", small: "Wait for the clue" };
  if (state.phase === "clue") {
    if (inQueue === 0) face = { cls: "first", big: "You're 1st!", small: "Answer out loud" };
    else if (inQueue > 0) face = { cls: "queued", big: `#${inQueue + 1} in line`, small: "Hang tight" };
    else if (locked) face = { cls: "locked", big: "Locked", small: "Out for this clue" };
    else face = { cls: "", big: "BUZZ IN", small: "Tap or press Space" };
  } else if (state.phase === "reveal") {
    face = state.answeredBy === player.id
      ? { cls: "first", big: "Correct!", small: "Points added" }
      : { cls: "locked", big: "Answer shown", small: "Next clue soon" };
  }

  return (
    <div className="stack" style={{ maxWidth: 560, margin: "0 auto", gap: 16 }}>
      <div className="card player-bar">
        <div>
          <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>Game {state.code}</div>
          <div style={{ fontWeight: 700 }}>{player.name}</div>
        </div>
        <div style={{ textAlign: "right" }}>
          <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>Score</div>
          <div className="pts">{player.score}</div>
        </div>
      </div>

      {state.current && state.phase !== "board" ? (
        <div className="clue-view" style={{ minHeight: 0, padding: "28px 22px" }}>
          <div className="meta">{state.current.category} · {state.current.points}</div>
          <div className="prompt" style={{ fontSize: "1.4rem" }}>{state.current.prompt}</div>
          {state.current.answer && <div className="answer">{state.current.answer}</div>}
        </div>
      ) : (
        <div className="card" style={{ textAlign: "center" }}>
          <h2 style={{ marginBottom: 4 }}>You&apos;re in, {player.name.split(" ")[0]}</h2>
          <p className="muted" style={{ marginTop: 0 }}>Waiting for your teacher to pick a clue.</p>
          <div className="row" style={{ justifyContent: "center", gap: 8 }}>
            {state.players.map((p) => <span key={p.id} className={`chip ${p.id === player.id ? "me" : ""}`}>{p.name}</span>)}
          </div>
        </div>
      )}

      <button className={`buzzer ${face.cls}`} disabled={!canBuzz} onClick={() => hub.current?.invoke("Buzz", code)}>
        <span className="big">{face.big}</span>
        <span className="small">{face.small}</span>
      </button>
    </div>
  );
}
