"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import BoardGrid from "@/components/BoardGrid";
import { showCode } from "@/lib/code";
import { displayChannel, type DisplayView } from "@/lib/display";

/**
 * The board for the classroom projector, opened from the host screen's "Open board window" button.
 * It mirrors the host screen through a BroadcastChannel (same browser), shows no answers until they're
 * revealed, and shows no scores. Clicking a tile here opens the clue on the host screen, which stays
 * the only place the hidden answer and the scores appear.
 */
export default function DisplayPage() {
  const { code } = useParams<{ code: string }>();
  const [view, setView] = useState<DisplayView | null>(null);
  const channel = useRef<BroadcastChannel | null>(null);

  useEffect(() => {
    const ch = new BroadcastChannel(displayChannel(code.toUpperCase()));
    channel.current = ch;
    ch.onmessage = (e: MessageEvent<{ type: string; view?: DisplayView }>) => {
      if (e.data?.type === "view" && e.data.view) setView(e.data.view);
    };
    ch.postMessage({ type: "hello" }); // ask the host screen for the current state
    document.title = "Eagle Quest board";
    return () => ch.close();
  }, [code]);

  const fullScreen = () => {
    if (document.fullscreenElement) document.exitFullscreen();
    else document.documentElement.requestFullscreen().catch(() => {});
  };

  return (
    <div className="display" onDoubleClick={(e) => { if (!(e.target as HTMLElement).closest("button")) fullScreen(); }}>
      {!view ? (
        <div className="stage">
          <div className="prompt" style={{ fontSize: "clamp(1.2rem, 2.5vw, 2rem)" }}>Waiting for the host screen…</div>
          <div className="who">Keep the host screen open in the other window.</div>
        </div>
      ) : (
        <>
          <div className="bar">
            <h1>{view.boardTitle}</h1>
            {view.phase !== "ended" && view.phase !== "waiting" && (
              <div className="join">Join at <span style={{ color: "#fff" }}>{view.joinUrl}</span><br />Code <b>{showCode(view.code)}</b></div>
            )}
          </div>
          {view.phase === "waiting" ? (
            <div className="stage">
              <div className="join-url" style={{ fontSize: `min(9vw, ${(92 / (view.joinUrl.length * 0.6)).toFixed(2)}vw)` }}>{view.joinUrl}</div>
              <div className="code">{showCode(view.code)}</div>
              <div className="who">{view.waiting} {view.waiting === 1 ? "student" : "students"} in</div>
            </div>
          ) : view.phase === "ended" ? (
            <div className="stage">
              <div className="meta">Thanks for playing!</div>
              {view.scores && view.scores.length > 0 && (
                <ol className={`final-scores ${view.scores.length > 5 ? "many" : ""}`} style={view.scores.length > 5 ? { gridTemplateRows: `repeat(${Math.ceil(view.scores.length / 2)}, auto)` } : undefined}>
                  {view.scores.map((t, i) => (
                    <li key={i}><span className="rank">{view.scores!.findIndex((o) => o.score === t.score) + 1}</span><span className="name">{t.name}</span><span className="pts">{t.score}</span></li>
                  ))}
                </ol>
              )}
            </div>
          ) : view.phase === "board" || !view.clue ? (
            <BoardGrid categories={view.categories} onPick={(cat, clue) => channel.current?.postMessage({ type: "pick", cat, clue })} />
          ) : (
            <div className="stage">
              <div className="meta">{view.clue.category} · {view.clue.points}</div>
              <div className="prompt">{view.clue.prompt}</div>
              {view.clue.answer && <div className="answer">{view.clue.answer}</div>}
              {view.answeredBy && <div className="who"><b>{view.answeredBy}</b> got it!</div>}
              {view.buzzedFirst && <div className="buzzed">{view.buzzedFirst}</div>}
            </div>
          )}
        </>
      )}
      <div className="corner">
        <button onClick={fullScreen}>Full screen</button>
      </div>
    </div>
  );
}
