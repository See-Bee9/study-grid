"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { cleanCode, showCode } from "@/lib/code";
import { teamColor } from "@/lib/teams";
import {
  applyStudentEvent, createHub, hubErrorMessage, STUDENT_EVENTS,
  type StudentFinal, type StudentState, type StudentTeam,
} from "@/lib/hub";

type Joined = { playerId: string; key: string; name: string };

export default function PlayPage() {
  const { code } = useParams<{ code: string }>();
  const hub = useRef<HubConnection | null>(null);
  const [state, setStateRaw] = useState<StudentState | null>(null);
  const stateRef = useRef<StudentState | null>(null);
  const [playerId, setPlayerId] = useState<string | null>(null);
  const [fatal, setFatal] = useState<string | null>(null);
  const [final, setFinal] = useState<StudentFinal | null>(null);
  const [removed, setRemoved] = useState(false);
  const storageKey = `sg-player-${cleanCode(code)}`;

  useEffect(() => {
    let cancelled = false;
    const conn = createHub(false);
    hub.current = conn;
    const setState = (s: StudentState) => { stateRef.current = s; setStateRaw(s); };

    // The server sends this student's whole view on join, rejoin and start, and whenever we ask (Resync).
    conn.on("snap", (s: StudentState) => setState(s));
    // Class-wide events carry the next sequence number. One we've already seen is ignored; a gap means we
    // missed something (a Wi-Fi blip), so ask for a fresh snapshot instead of guessing.
    for (const method of STUDENT_EVENTS) {
      conn.on(method, (e: { seq: number }) => {
        const s = stateRef.current;
        if (!s || e.seq <= s.seq) return;
        if (e.seq !== s.seq + 1) { conn.invoke("Resync", code).catch(() => {}); return; }
        setState(applyStudentEvent(s, method, e));
      });
    }
    conn.on("team", (t: StudentTeam) => { const s = stateRef.current; if (s) setState({ ...s, team: t }); });
    conn.on("removed", () => { setRemoved(true); localStorage.removeItem(storageKey); });
    conn.on("over", (f: StudentFinal) => { setFinal(f); localStorage.removeItem(storageKey); });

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
        // No extra click: entering the code is the join.
        const res = await conn.invoke<Joined>("JoinRoom", code, null);
        localStorage.setItem(storageKey, res.key); // keep it even if unmounted, so a remount rejoins as the same player
        if (!cancelled) setPlayerId(res.playerId);
      } catch (e) {
        if (!cancelled) setFatal(hubErrorMessage(e));
      }
    }, 0);
    return () => { cancelled = true; clearTimeout(timer); conn.stop(); };
  }, [code, storageKey]);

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

  if (final) {
    return (
      <div className="card narrow stack" style={{ textAlign: "center" }}>
        <h1>Game over</h1>
        {final.team && (
          <p style={{ fontSize: "1.3rem" }}>{final.team} finished #{final.place} with <b>{final.score}</b> points.</p>
        )}
      </div>
    );
  }

  if (removed) {
    return (
      <div className="card narrow">
        <p>Your teacher removed you from this game.</p>
        <button className="btn" onClick={() => { localStorage.removeItem(storageKey); window.location.reload(); }}>Join again</button>
      </div>
    );
  }

  if (!playerId || !state) {
    return <p className="muted">Joining game {showCode(code)}…</p>;
  }

  // The team buzzes, gets locked out and scores as one.
  const { me, team } = state;
  const side = team?.id ?? me.id;
  const color = team ? teamColor(team.index) : undefined;
  const inQueue = state.buzz.order.findIndex((b) => b.team === side);
  const locked = state.buzz.lockedOut.includes(side);
  const teammateBuzzed = team && inQueue >= 0 && state.buzz.order[inQueue].by !== me.id;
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
          <div style={{ fontWeight: 700 }}>{me.name}{team && <span className="muted"> on <b style={{ color }}>{team.name}</b></span>}</div>
        </div>
        {team && (
          <div style={{ textAlign: "right" }}>
            <div className="muted" style={{ fontSize: ".75rem", fontWeight: 600 }}>Team score</div>
            <div className="pts">{team.score}</div>
          </div>
        )}
      </div>

      {state.clue && state.phase !== "board" ? (
        <div className="clue-view" style={{ minHeight: 0, padding: "28px 22px" }}>
          <div className="meta">{state.clue.category} · {state.clue.points}</div>
          <div className="prompt" style={{ fontSize: "1.4rem" }}>{state.clue.prompt}</div>
          {state.clue.answer && <div className="answer">{state.clue.answer}</div>}
        </div>
      ) : (
        <div className="card" style={{ textAlign: "center" }}>
          <h2 style={{ marginBottom: 4 }}>You&apos;re in as {me.name}</h2>
          <p className="muted" style={{ marginTop: 0 }}>
            That&apos;s your nickname for this game.{" "}
            {!state.started
              ? "Waiting for your teacher to start. You'll be put on a team when the game begins."
              : <>{team && <>You&apos;re on <b style={{ color }}>{team.name}</b>. </>}Waiting for your teacher to pick a clue.</>}
          </p>
          <div className="row" style={{ justifyContent: "center", gap: 8 }}>
            {(team ? team.members : [me.name]).map((n) => <span key={n} className={`chip ${n === me.name ? "me" : ""}`}>{n}</span>)}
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
