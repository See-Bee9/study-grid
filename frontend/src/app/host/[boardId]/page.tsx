"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import BoardGrid from "@/components/BoardGrid";
import Standings from "@/components/Standings";
import { BRAND } from "@/lib/brand";
import { showCode } from "@/lib/code";
import { displayChannel, toDisplayView } from "@/lib/display";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

export default function HostPage() {
  const { boardId } = useParams<{ boardId: string }>();
  const hub = useRef<HubConnection | null>(null);
  const [state, setState] = useState<RoomState | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [ended, setEnded] = useState(false);
  const [copied, setCopied] = useState<"ok" | "failed" | null>(null);

  useEffect(() => {
    const conn = createHub(true);
    hub.current = conn;
    const key = `sg-host-${boardId}`;
    conn.on("state", (s: RoomState) => setState(s));
    conn.on("ended", (s: RoomState) => { setState(s); setEnded(true); sessionStorage.removeItem(key); });

    const attach = async () => {
      // ?code= comes from an AI assistant that started the game (MCP start_game).
      const fromLink = new URLSearchParams(window.location.search).get("code");
      if (fromLink) sessionStorage.setItem(key, fromLink.toUpperCase());
      const saved = sessionStorage.getItem(key);
      if (saved) {
        try { await conn.invoke("ResumeHost", saved); return; } catch { sessionStorage.removeItem(key); }
      }
      const { code } = await conn.invoke<{ code: string }>("CreateRoom", Number(boardId));
      sessionStorage.setItem(key, code);
    };
    conn.onreconnected(() => { attach().catch((e) => setError(hubErrorMessage(e))); });
    // Start on the next tick: React dev mode mounts effects twice, and a connection stopped mid-negotiation
    // logs a scary (harmless) error. The first mount's timer is cleared before it ever fires.
    let cancelled = false;
    const timer = setTimeout(() => {
      conn.start().then(attach).catch((e) => { if (!cancelled) setError(hubErrorMessage(e)); });
    }, 0);
    return () => { cancelled = true; clearTimeout(timer); conn.stop(); };
  }, [boardId]);

  // Keep the projector window (if open) in step with this screen.
  useEffect(() => {
    if (!state) return;
    const ch = new BroadcastChannel(displayChannel(state.code));
    const send = () => ch.postMessage({ type: "view", view: toDisplayView(state, `${window.location.host}/join`, ended) });
    send();
    ch.onmessage = (e: MessageEvent<{ type: string; cat?: number; clue?: number }>) => {
      if (e.data?.type === "hello") send();
      // A tile clicked in the projector window opens that clue here, exactly like clicking it on this screen.
      if (e.data?.type === "pick" && state.started && state.phase === "board" && !ended)
        hub.current?.invoke("OpenClue", state.code, e.data.cat, e.data.clue).catch((err) => setError(hubErrorMessage(err)));
    };
    return () => ch.close();
  }, [state, ended]);

  const openDisplay = () => {
    if (!state) return;
    window.open(`/display/${state.code}`, `sg-display-${state.code}`, "popup,width=1280,height=760");
  };

  const call = (method: string, ...args: unknown[]) =>
    hub.current?.invoke(method, state?.code, ...args).catch((e) => setError(hubErrorMessage(e)));

  if (error) return <p className="error">{error}</p>;
  if (!state) return <p className="muted">Setting up the game…</p>;

  const byId = Object.fromEntries(state.players.map((p) => [p.id, p]));
  const joinUrl = typeof window !== "undefined" ? `${window.location.host}/join` : "/join";
  // The short link carries the code, so a student who clicks it lands straight in this game.
  const inviteLink = typeof window !== "undefined" ? `${window.location.origin}/${state.code}` : `/${state.code}`;
  const copyInvite = async () => {
    const text = `Join our ${BRAND.name} game: ${inviteLink}\nOr go to ${joinUrl} and type the code ${showCode(state.code)}.`;
    try {
      await navigator.clipboard.writeText(text);
      setCopied("ok");
    } catch {
      setCopied("failed"); // the link is on screen to copy by hand
    }
    setTimeout(() => setCopied(null), 2500);
  };
  // Every laptop is a seat: it buzzes, gets locked out and scores on its own, under its random nickname.
  const count = state.players.length;
  const label = (id: string) => byId[id]?.name ?? "?";
  // Lots of laptops can buzz at once; the line under the judge buttons names the next few and counts the rest.
  const nextUp = state.buzzQueue.slice(1);
  const nextLine = nextUp.length > 4 ? `${nextUp.slice(0, 4).map(label).join(", ")} +${nextUp.length - 4} more` : nextUp.map(label).join(", ");
  const ranked = [...state.players].sort((a, b) => b.score - a.score);

  if (ended) {
    return (
      <div className="card narrow stack">
        <h1>Final scores</h1>
        {ranked.map((p, i) => <div key={p.id} className="row" style={{ justifyContent: "space-between" }}><b>{i + 1}. {p.name}</b><span>{p.score}</span></div>)}
        <Link className="btn" href="/">Back to boards</Link>
      </div>
    );
  }

  return (
    <div className="stack" style={{ gap: 16 }}>
      <div className="host-head">
        <div>
          <div className="eyebrow">Live class game</div>
          <h1 style={{ margin: "4px 0 0" }}>{state.boardTitle}</h1>
        </div>
        <div className="join-card">
          <div className="where">Students join at<br /><b>{joinUrl}</b></div>
          <span className="room-code">{showCode(state.code)}</span>
        </div>
      </div>
      <div className="toolbar">
        <button className="btn icon-btn hint-start" data-hint="Open the board in its own window for the projector" aria-label="Open board window" onClick={openDisplay}>
          {/* a screen with an arrow out of it */}
          <svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
            <rect x="2" y="4" width="15" height="11" /><path d="M7 19h5M9.5 15v4" /><path d="M15 2h7v7M22 2l-8 8" />
          </svg>
        </button>
        <button className="btn bad icon-btn" style={{ marginLeft: "auto" }} data-hint="End game" aria-label="End game" onClick={() => { if (confirm("End the game for everyone?")) call("EndGame"); }}>
          {/* stop */}
          <svg viewBox="0 0 24 24" width="18" height="18" fill="currentColor" aria-hidden="true"><rect x="5" y="5" width="14" height="14" /></svg>
        </button>
      </div>

      {/* One fixed-size box for the waiting room, the board and the clue, so the page never jumps during play. */}
      <div className="game-stage">
      {!state.started ? (
        <div className="waiting-room">
          <div className="eyebrow" style={{ color: "var(--gold)" }}>Waiting room</div>
          <div className="count">{count} {count === 1 ? "laptop" : "laptops"} in</div>
          <div className="row" style={{ justifyContent: "center", gap: 6, maxWidth: 900 }}>
            {state.players.map((p) => (
              <span key={p.id} className={`chip ${p.connected ? "" : "offline"}`}>
                {p.name}
                <button className="chip-x" title={`Remove ${p.name} from the game`} onClick={() => call("RemovePlayer", p.id)}>×</button>
              </span>
            ))}
          </div>
          <div className="invite-row">
            <span className="invite-link">{inviteLink.replace(/^https?:\/\//, "")}</span>
            <button className="btn secondary" onClick={copyInvite}>
              {copied === "ok" ? "Copied!" : copied === "failed" ? "Couldn't copy, select the link" : "Copy invite to clipboard"}
            </button>
          </div>
          <button className="btn" style={{ fontSize: "1.1rem", padding: "14px 32px" }} onClick={() => call("StartGame")}>Start game</button>
        </div>
      ) : state.phase === "board" || !state.current ? (
        <BoardGrid categories={state.categories} onPick={(cat, clue) => call("OpenClue", cat, clue)} />
      ) : (
        <div className="clue-view fixed">
          <div className="clue-main">
            <div className="meta">{state.current.category} · {state.current.points}</div>
            <div className="prompt">{state.current.prompt}</div>
            {state.phase === "reveal"
              ? <div className="answer">{state.current.answer}</div>
              : <div className="host-note">Answer (only you see this): <b>{state.current.answer}</b></div>}
          </div>
          {/* Buzz area: always the same height, whether nobody, one or many have buzzed. */}
          <div className="buzz-slot">
            {state.phase === "reveal" ? (
              state.answeredBy
                ? <div className="buzz-line">{byId[state.answeredBy]?.name} got it!</div>
                : <div className="host-note">Answer shown</div>
            ) : state.buzzQueue.length > 0 ? (
              <>
                <div className="buzz-line"><span style={{ color: "var(--gold)" }}>{label(state.buzzQueue[0])}</span> buzzed in first</div>
                <div className="row" style={{ justifyContent: "center" }}>
                  <button className="btn good" onClick={() => call("Judge", state.buzzQueue[0], true)}>Correct</button>
                  <button className="btn bad" onClick={() => call("Judge", state.buzzQueue[0], false)}>Incorrect</button>
                </div>
                <div className="host-note next">{nextUp.length > 0 ? <>Next: {nextLine}</> : "\u00a0"}</div>
              </>
            ) : (
              <div className="host-note">Waiting for someone to buzz in…</div>
            )}
          </div>
          <div className="row" style={{ justifyContent: "center" }}>
            {state.phase === "clue" && <button className="btn ghost" onClick={() => call("Reveal")}>Reveal answer</button>}
            {state.answeredBy
              ? <button key="done" className="btn good shake" onClick={() => call("BackToBoard")}>Back to board</button>
              : <button className="btn secondary" onClick={() => call("BackToBoard")}>Back to board</button>}
          </div>
        </div>
      )}
      </div>

      {state.started && <div className="card" style={{ padding: 20 }}>
        <div className="section-head">
          <h3>Scores <span className="muted" style={{ fontWeight: 600 }}>({count} {count === 1 ? "laptop" : "laptops"})</span></h3>
          <span className="muted" style={{ fontSize: ".8rem" }}>Only you see scores</span>
        </div>
        {count === 0 && <p className="muted" style={{ margin: 0 }}>Waiting for laptops. Each one gets a random nickname when it joins; nobody types a name.</p>}
        {count > 0 && <div className="scores-layout">
          <div>
            <div className="eyebrow" style={{ marginBottom: 8 }}>{count > Standings.LIMIT ? `Top ${Standings.LIMIT}` : "Standings"}</div>
            <Standings players={state.players} />
          </div>
          {/* Seats stay in the order they joined, so the teacher always finds a laptop in the same place. */}
          <div className={`scoreboard seats ${count > 6 ? "many" : ""}`}>
            {state.players.map((p) => (
              <div key={p.id} className={`score ${state.buzzQueue[0] === p.id ? "buzzed" : ""} ${p.connected ? "" : "offline"}`}>
                <div className="score-head">
                  <div className="name">{p.name}</div>
                  <div className="pts">{p.score}</div>
                </div>
                <div className="row" style={{ gap: 4 }}>
                  {state.phase === "clue" && state.current && !state.lockedOut.includes(p.id) && (
                    <button className="btn small good" title="Award this clue" onClick={() => call("Judge", p.id, true)}>✓</button>
                  )}
                  <button className="btn small ghost" title="+100" onClick={() => call("AdjustScore", p.id, 100)}>+100</button>
                  <button className="btn small ghost" title="-100" onClick={() => call("AdjustScore", p.id, -100)}>−100</button>
                  <button className="btn small ghost" title={`Remove ${p.name} from the game`} onClick={() => call("RemovePlayer", p.id)}>×</button>
                </div>
              </div>
            ))}
          </div>
        </div>}
      </div>}
    </div>
  );
}
