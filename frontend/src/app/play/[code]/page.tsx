"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { cleanCode, showCode } from "@/lib/code";
import { teamColor } from "@/lib/teams";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

type Lobby = { code: string; boardTitle: string };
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
  const storageKey = `sg-player-${cleanCode(code)}`;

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
        const res = await conn.invoke<Joined>("JoinRoom", code, key);
        if (!cancelled) setPlayerId(res.playerId);
        return true;
      } catch {
        localStorage.removeItem(storageKey); // the teacher removed this player; join again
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

  async function join() {
    setError(null);
    try {
      const res = await hub.current!.invoke<Joined>("JoinRoom", code, null);
      localStorage.setItem(storageKey, res.key);
      setPlayerId(res.playerId);
    } catch (e) {
      setError(hubErrorMessage(e));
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
    if (!lobby) return <p className="muted">Finding game {showCode(code)}…</p>;
    return (
      <div className="card narrow">
        <div className="eyebrow">Game {showCode(lobby.code)}</div>
        <h2 style={{ marginTop: 6 }}>{lobby.boardTitle}</h2>
        <p className="muted">You&apos;ll get a nickname for this game. No name needed.</p>
        <button className="btn block" autoFocus onClick={join}>Join game</button>
        {error && <p className="error" style={{ marginBottom: 0 }}>{error}</p>}
      </div>
    );
  }

  const player = state?.players.find((p) => p.id === playerId);
  if (ended) {
    const team = player?.teamId ? state?.players.find((p) => p.id === player.teamId) : null;
    const sides = (state?.players ?? []).filter((p) => (team ? p.isLocal : !p.teamId));
    const ranked = [...sides].sort((a, b) => b.score - a.score);
    const place = ranked.findIndex((p) => p.id === (team?.id ?? playerId)) + 1;
    return (
      <div className="card narrow stack" style={{ textAlign: "center" }}>
        <h1>Game over</h1>
        <p style={{ fontSize: "1.3rem" }}>
          {team ? <>{team.name} finished #{place} with <b>{team.score}</b> points.</> : <>You finished #{place} with <b>{player?.score ?? 0}</b> points.</>}
        </p>
      </div>
    );
  }
  if (!state || !player) {
    if (state && !player) {
      return (
        <div className="card narrow">
          <p>Your teacher removed you from this game.</p>
          <button className="btn" onClick={() => { localStorage.removeItem(storageKey); window.location.reload(); }}>Join again</button>
        </div>
      );
    }
    return <p className="muted">Joining game {showCode(code)}…</p>;
  }

  // In team play the team buzzes, gets locked out and scores as one.
  const team = player.teamId ? state.players.find((p) => p.id === player.teamId) ?? null : null;
  const side = team?.id ?? player.id;
  const color = team ? teamColor(state.players.filter((p) => p.isLocal).findIndex((p) => p.id === team.id)) : undefined;
  const inQueue = state.buzzQueue.indexOf(side);
  const locked = state.lockedOut.includes(side);
  const teammateBuzzed = team && inQueue >= 0 && state.buzzedBy?.[side] !== player.id;
  const canBuzz = state.phase === "clue" && !locked && inQueue < 0;

  // The buzzer shows its state in its own face, like the mockups: ready, first, in line, or locked.
  let face = { cls: "locked", big: "Locked", small: "Wait for the clue" };
  if (!state.started) face = { cls: "locked", big: "Waiting", small: "Your teacher will start soon" };
  else if (state.phase === "clue") {
    if (inQueue === 0) face = teammateBuzzed
      ? { cls: "first", big: "Team's 1st!", small: "Your teammate answers" }
      : { cls: "first", big: "You're 1st!", small: "Answer out loud" };
    else if (inQueue > 0) face = { cls: "queued", big: `#${inQueue + 1} in line`, small: team ? "Your team is in line" : "Hang tight" };
    else if (locked) face = { cls: "locked", big: "Locked", small: "Out for this clue" };
    else face = { cls: "", big: "BUZZ IN", small: "Tap or press Space" };
  } else if (state.phase === "reveal") {
    face = state.answeredBy === side
      ? { cls: "first", big: "Correct!", small: "Points added" }
      : { cls: "locked", big: "Answer shown", small: "Next clue soon" };
  }

  return (
    <div className="stack" style={{ maxWidth: 560, margin: "0 auto", gap: 16 }}>
      <div className="card player-bar">
        <div>
          <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>Game {showCode(state.code)}</div>
          <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>You are</div>
          <div style={{ fontWeight: 700 }}>{player.name}{team && <span className="muted"> on <b style={{ color }}>{team.name}</b></span>}</div>
        </div>
        <div style={{ textAlign: "right" }}>
          <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>{team ? "Team score" : "Score"}</div>
          <div className="pts">{team ? team.score : player.score}</div>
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
          <h2 style={{ marginBottom: 4 }}>You&apos;re in as {player.name}</h2>
          <p className="muted" style={{ marginTop: 0 }}>
            That&apos;s your nickname for this game.{" "}
            {!state.started
              ? "Waiting for your teacher to start. You'll be put on a team when the game begins."
              : <>{team && <>You&apos;re on <b style={{ color }}>{team.name}</b>. </>}Waiting for your teacher to pick a clue.</>}
          </p>
          <div className="row" style={{ justifyContent: "center", gap: 8 }}>
            {state.players.filter((p) => !p.isLocal && (!team || p.teamId === team.id))
              .map((p) => <span key={p.id} className={`chip ${p.id === player.id ? "me" : ""}`}>{p.name}</span>)}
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
