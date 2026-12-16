import * as signalR from "@microsoft/signalr";

const HUB_URL = process.env.NEXT_PUBLIC_HUB_URL || "/hubs/game";

/** Opens a live-game connection. Hosts pass withAuth so the API knows who they are. */
export function createHub(withAuth: boolean) {
  return new signalR.HubConnectionBuilder()
    .withUrl(HUB_URL, withAuth
      ? {
          accessTokenFactory: async () => {
            const res = await fetch("/api/token", { cache: "no-store" });
            if (!res.ok) throw new Error("Not signed in");
            return (await res.json()).token as string;
          },
        }
      : {})
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();
}

export function hubErrorMessage(e: unknown) {
  const msg = e instanceof Error ? e.message : String(e);
  // SignalR prefixes server HubException messages with this text.
  return msg.replace(/^.*HubException: /, "");
}

export type RoomState = {
  code: string;
  boardTitle: string;
  phase: "board" | "clue" | "reveal";
  categories: { name: string; clues: { points: number; used: boolean }[] }[];
  players: { id: string; name: string; score: number; isLocal: boolean; teamId: string | null; connected: boolean }[];
  current: null | { cat: number; clue: number; category: string; points: number; prompt: string; answer: string | null };
  /** False while students are in the waiting room. */
  started: boolean;
  buzzQueue: string[];
  /** Team play: which student's buzz queued each team (team id → student id). */
  buzzedBy: Record<string, string>;
  lockedOut: string[];
  answeredBy: string | null;
  remaining: number;
};

// ---------- Student side: small events instead of the whole game ----------

export type StudentTeam = { id: string; name: string; index: number; score: number; members: string[] };
export type StudentBuzz = { order: { team: string; by: string | null }[]; lockedOut: string[] };
export type StudentClue = { category: string; points: number; prompt: string; answer: string | null };

/**
 * One student's view of the game. The server sends it whole on join, rejoin, start and Resync ("snap"),
 * then keeps it current with class-wide events ("clue", "buzz", "reveal", "board", each with the next
 * sequence number) and events just for this student's team ("team").
 */
export type StudentState = {
  seq: number;
  code: string;
  boardTitle: string;
  started: boolean;
  phase: "board" | "clue" | "reveal";
  me: { id: string; name: string };
  team: StudentTeam | null;
  clue: StudentClue | null;
  buzz: StudentBuzz;
  answeredBy: string | null;
};

export type StudentFinal = { team: string | null; place: number; score: number };

const noBuzz: StudentBuzz = { order: [], lockedOut: [] };

/** Applies a class-wide event to a student's state. Pure, so the page and the tests share it. */
export function applyStudentEvent(s: StudentState, method: string, e: { seq: number; clue?: StudentClue; buzz?: StudentBuzz; answer?: string; answeredBy?: string | null }): StudentState {
  switch (method) {
    case "clue": return { ...s, seq: e.seq, phase: "clue", clue: e.clue!, buzz: noBuzz, answeredBy: null };
    case "buzz": return { ...s, seq: e.seq, buzz: e.buzz! };
    case "reveal": return { ...s, seq: e.seq, phase: "reveal", clue: s.clue && { ...s.clue, answer: e.answer ?? null }, answeredBy: e.answeredBy ?? null };
    case "board": return { ...s, seq: e.seq, phase: "board", clue: null, buzz: noBuzz, answeredBy: null };
    default: return { ...s, seq: e.seq };
  }
}

export const STUDENT_EVENTS = ["clue", "buzz", "reveal", "board"] as const;
