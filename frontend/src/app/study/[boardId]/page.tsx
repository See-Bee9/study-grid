"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import BoardGrid from "@/components/BoardGrid";
import { api, type Board, type Clue } from "@/lib/api";
import { isProbablyCorrect } from "@/lib/answers";

type Result = { cat: number; clue: number; correct: boolean };

export default function StudyPage() {
  const { boardId } = useParams<{ boardId: string }>();
  const [board, setBoard] = useState<Board | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [results, setResults] = useState<Result[]>([]);
  const [current, setCurrent] = useState<{ cat: number; clue: number } | null>(null);
  const [guess, setGuess] = useState("");
  const [checked, setChecked] = useState<null | boolean>(null);

  useEffect(() => {
    api<Board>(`/boards/${boardId}`).then(setBoard).catch((e) => setError(e.message));
  }, [boardId]);

  const used = useMemo(() => new Set(results.map((r) => `${r.cat}:${r.clue}`)), [results]);
  if (error) return <p className="error">{error}</p>;
  if (!board) return <p className="muted">Loading…</p>;

  const cats = board.content.categories;
  const total = cats.reduce((n, c) => n + c.clues.length, 0);
  const score = results.reduce((n, r) => n + (r.correct ? cats[r.cat].clues[r.clue].points : 0), 0);
  const clue: Clue | null = current ? cats[current.cat].clues[current.clue] : null;
  const done = results.length === total;

  function record(correct: boolean) {
    if (!current) return;
    setResults((r) => [...r.filter((x) => !(x.cat === current.cat && x.clue === current.clue)), { ...current, correct }]);
    setCurrent(null);
    setGuess("");
    setChecked(null);
  }

  function check(e: React.FormEvent) {
    e.preventDefault();
    if (clue) setChecked(isProbablyCorrect(guess, clue.answer));
  }

  const missed = results.filter((r) => !r.correct);

  return (
    <div className="stack" style={{ gap: 18 }}>
      <div className="row" style={{ justifyContent: "space-between" }}>
        <div>
          <h1 style={{ marginBottom: 4 }}>{board.title}</h1>
          <span className="muted">Solo study · {results.length} of {total} answered</span>
        </div>
        <div className="score"><div className="name">Your score</div><div className="pts">{score}</div></div>
      </div>

      {clue && current ? (
        <div className="clue-view">
          <div className="meta">{cats[current.cat].name} · {clue.points}</div>
          <div className="prompt">{clue.prompt}</div>
          {checked === null ? (
            <form onSubmit={check} className="row" style={{ justifyContent: "center" }}>
              <input autoFocus value={guess} onChange={(e) => setGuess(e.target.value)} placeholder="Type your answer" style={{ maxWidth: 420 }} />
              <button className="btn">Check</button>
              <button type="button" className="btn ghost" style={{ color: "#fff" }} onClick={() => setChecked(false)}>Show answer</button>
            </form>
          ) : (
            <>
              <div className="answer">{clue.answer}</div>
              <div style={{ fontWeight: 800, fontSize: "1.2rem" }}>
                {guess ? (checked ? "Looks right!" : "Not quite.") : "Did you know it?"}
              </div>
              <div className="row" style={{ justifyContent: "center" }}>
                <button className="btn good" onClick={() => record(true)}>{checked ? "Got it" : "I actually got it"}</button>
                <button className="btn bad" onClick={() => record(false)}>{checked ? "Actually I missed it" : "I missed it"}</button>
              </div>
            </>
          )}
        </div>
      ) : (
        <BoardGrid
          categories={cats.map((c, ci) => ({ name: c.name, clues: c.clues.map((cl, i) => ({ points: cl.points, used: used.has(`${ci}:${i}`) })) }))}
          onPick={(cat, clue) => setCurrent({ cat, clue })}
        />
      )}

      {done && (
        <div className="card stack">
          <h2>Board complete: {score} points</h2>
          {missed.length === 0 ? <p>You got every one. Nice work!</p> : (
            <>
              <p>Review the {missed.length} you missed:</p>
              <table>
                <thead><tr><th>Category</th><th>Clue</th><th>Answer</th></tr></thead>
                <tbody>
                  {missed.map((m) => {
                    const c = cats[m.cat].clues[m.clue];
                    return <tr key={`${m.cat}:${m.clue}`}><td>{cats[m.cat].name}</td><td>{c.prompt}</td><td><b>{c.answer}</b></td></tr>;
                  })}
                </tbody>
              </table>
            </>
          )}
          <div className="row">
            <button className="btn" onClick={() => setResults([])}>Play again</button>
            {missed.length > 0 && <button className="btn secondary" onClick={() => setResults((r) => r.filter((x) => x.correct))}>Retry missed only</button>}
            <Link className="btn ghost" href="/">Back to boards</Link>
          </div>
        </div>
      )}
    </div>
  );
}
