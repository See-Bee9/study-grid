import type { RoomState } from "./hub";

/**
 * What the projector window shows. The host screen sends it over a BroadcastChannel in the same browser,
 * so the projector window never connects to the server and never receives an answer before it's revealed.
 * Scores stay on the teacher's own screen until the game ends; then the projector shows them.
 */
export type DisplayView = {
  code: string;
  boardTitle: string;
  joinUrl: string;
  phase: RoomState["phase"] | "ended" | "waiting";
  /** Students in the waiting room (shown before the start). */
  waiting: number;
  categories: RoomState["categories"];
  clue: null | { category: string; points: number; prompt: string; answer: string | null };
  buzzedFirst: string | null;
  answeredBy: string | null;
  /** Only once the game has ended: teams (or players, in games without teams), highest score first. */
  scores: { name: string; score: number }[] | null;
};

export const displayChannel = (code: string) => `sg-display-${code}`;

export function toDisplayView(s: RoomState, joinUrl: string, ended: boolean): DisplayView {
  const name = (id: string | null | undefined) => (id ? s.players.find((p) => p.id === id)?.name ?? null : null);
  const revealed = s.phase === "reveal";
  return {
    code: s.code,
    boardTitle: s.boardTitle,
    joinUrl,
    phase: ended ? "ended" : !s.started ? "waiting" : s.phase,
    waiting: s.players.filter((p) => !p.isLocal).length,
    categories: s.categories,
    clue: s.current && s.phase !== "board"
      ? { category: s.current.category, points: s.current.points, prompt: s.current.prompt, answer: revealed ? s.current.answer : null }
      : null,
    // Just the team (or player, in games without teams): no student nickname on the projector.
    buzzedFirst: s.phase === "clue" && s.buzzQueue[0] ? name(s.buzzQueue[0]) : null,
    answeredBy: revealed ? name(s.answeredBy) : null,
    scores: ended ? finalScores(s) : null,
  };
}

function finalScores(s: RoomState) {
  const teams = s.players.filter((p) => p.isLocal);
  return [...(teams.length ? teams : s.players)]
    .sort((a, b) => b.score - a.score)
    .map((p) => ({ name: p.name, score: p.score }));
}
