"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import BoardGrid from "@/components/BoardGrid";
import { createHub, hubErrorMessage, type RoomState } from "@/lib/hub";

export default function HostPage() {
  const { boardId } = useParams<{ boardId: string }>();
  const hub = useRef<HubConnection | null>(null);
  const [state, setState] = useState<RoomState | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [teamName, setTeamName] = useState("");
  const [rosterText, setRosterText] = useState("");
  const [rosterOpen, setRosterOpen] = useState(false);
  const [ended, setEnded] = useState(false);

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

  const call = (method: string, ...args: unknown[]) =>
    hub.current?.invoke(method, state?.code, ...args).catch((e) => setError(hubErrorMessage(e)));

  if (error) return <p className="error">{error}</p>;
  if (!state) return <p className="muted">Setting up the game…</p>;

  const byId = Object.fromEntries(state.players.map((p) => [p.id, p]));
  const joinUrl = typeof window !== "undefined" ? `${window.location.host}/join` : "/join";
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
      <div className="row" style={{ justifyContent: "space-between" }}>
        <div>
          <div className="eyebrow">Live class game</div>
          <h1 style={{ margin: "4px 0 2px" }}>{state.boardTitle}</h1>
          <span className="muted">Students join at <b>{joinUrl}</b> with code</span>{" "}
          <span className="room-code">{state.code}</span>
        </div>
        <div className="row">
          <form className="row" onSubmit={(e) => { e.preventDefault(); if (teamName.trim()) { call("AddTeam", teamName); setTeamName(""); } }}>
            <input value={teamName} onChange={(e) => setTeamName(e.target.value)} placeholder="Add a team (no device)" style={{ width: 210 }} />
            <button className="btn small secondary">Add</button>
          </form>
          <button className="btn small ghost" onClick={() => { if (confirm("End the game for everyone?")) call("EndGame"); }}>End game</button>
        </div>
      </div>

      {state.phase === "board" || !state.current ? (
        <BoardGrid categories={state.categories} onPick={(cat, clue) => call("OpenClue", cat, clue)} />
      ) : (
        <div className="clue-view">
          <div className="meta">{state.current.category} · {state.current.points}</div>
          <div className="prompt">{state.current.prompt}</div>
          {state.phase === "reveal" && <div className="answer">{state.current.answer}</div>}
          {state.phase === "clue" && <div className="host-note">Answer (only you see this): <b>{state.current.answer}</b></div>}
          {state.phase === "reveal" && state.answeredBy && <div style={{ fontWeight: 800 }}>{byId[state.answeredBy]?.name} got it!</div>}
          {state.phase === "clue" && state.buzzQueue.length > 0 && (
            <div className="stack" style={{ alignItems: "center" }}>
              <div style={{ fontSize: "1.3rem", fontWeight: 800 }}><span style={{ color: "var(--gold)" }}>{byId[state.buzzQueue[0]]?.name}</span> buzzed in first</div>
              <div className="row">
                <button className="btn good" onClick={() => call("Judge", state.buzzQueue[0], true)}>Correct</button>
                <button className="btn bad" onClick={() => call("Judge", state.buzzQueue[0], false)}>Incorrect</button>
              </div>
              {state.buzzQueue.length > 1 && <div className="host-note">Next: {state.buzzQueue.slice(1).map((id) => byId[id]?.name).join(", ")}</div>}
            </div>
          )}
          <div className="row" style={{ justifyContent: "center" }}>
            {state.phase === "clue" && <button className="btn ghost" onClick={() => call("Reveal")}>Reveal answer</button>}
            <button className="btn secondary" onClick={() => call("BackToBoard")}>Back to board</button>
          </div>
        </div>
      )}

      <div className="card stack" style={{ gap: 10 }}>
        <div className="row" style={{ justifyContent: "space-between" }}>
          <div>
            <h3 style={{ margin: 0 }}>Class list</h3>
            <span className="muted" style={{ fontSize: ".9rem" }}>
              {state.roster ? `${state.roster.length} names. Students tap their name to join.` : "None yet. Students type their own names. Paste your class list so they pick from it instead."}
            </span>
          </div>
          <button className="btn small ghost" onClick={() => { setRosterText((state.roster ?? []).join("\n")); setRosterOpen((o) => !o); }}>
            {rosterOpen ? "Close" : state.roster ? "Edit list" : "Add class list"}
          </button>
        </div>
        {rosterOpen && (
          <form className="stack" onSubmit={(e) => {
            e.preventDefault();
            const names = rosterText.split(/[\n,]/).map((n) => n.trim()).filter(Boolean);
            call("SetRoster", names);
            setRosterOpen(false);
          }}>
            <textarea rows={6} value={rosterText} onChange={(e) => setRosterText(e.target.value)} placeholder={"One name per line, e.g.\nSam R.\nJordan T."} />
            <div className="row">
              <button className="btn small">Save list</button>
              <span className="muted" style={{ fontSize: ".85rem" }}>First name and last initial is plenty. Clear the box to let students type names.</span>
            </div>
          </form>
        )}
      </div>

      <div className="stack" style={{ gap: 8 }}>
        <h3 style={{ margin: 0 }}>Players &amp; teams ({state.players.length})</h3>
        {state.players.length === 0 && <p className="muted" style={{ margin: 0 }}>Waiting for players. You can also add teams without devices and award points by hand.</p>}
        <div className="scoreboard">
          {ranked.map((p) => (
            <div key={p.id} className={`score ${state.buzzQueue[0] === p.id ? "buzzed" : ""} ${p.connected ? "" : "offline"}`}>
              <div className="name">{p.name}{p.isLocal ? " (team)" : ""}</div>
              <div className="pts">{p.score}</div>
              <div className="row" style={{ gap: 4 }}>
                {state.phase === "clue" && state.current && !state.lockedOut.includes(p.id) && (
                  <button className="btn small good" title="Award this clue" onClick={() => call("Judge", p.id, true)}>✓</button>
                )}
                <button className="btn small ghost" title="+100" onClick={() => call("AdjustScore", p.id, 100)}>+100</button>
                <button className="btn small ghost" title="-100" onClick={() => call("AdjustScore", p.id, -100)}>−100</button>
                <button className="btn small ghost" title="Remove" onClick={() => call("RemovePlayer", p.id)}>×</button>
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}
