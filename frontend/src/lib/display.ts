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
  /** Only once the game has ended: the top ten laptops, highest score first. */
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
    waiting: s.players.length,
    categories: s.categories,
    clue: s.current && s.phase !== "board"
      ? { category: s.current.category, points: s.current.points, prompt: s.current.prompt, answer: revealed ? s.current.answer : null }
      : null,
    // The laptop's random nickname: the only name a laptop has.
    buzzedFirst: s.phase === "clue" && s.buzzQueue[0] ? name(s.buzzQueue[0]) : null,
    answeredBy: revealed ? name(s.answeredBy) : null,
    scores: ended ? finalScores(s) : null,
  };
}

/** The top laptops, highest score first (the projector has room for ten). */
function finalScores(s: RoomState) {
  return [...s.players]
    .sort((a, b) => b.score - a.score)
    .slice(0, 10)
    .map((p) => ({ name: p.name, score: p.score }));
}
