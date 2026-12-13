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
  players: { id: string; name: string; score: number; isLocal: boolean; connected: boolean }[];
  current: null | { cat: number; clue: number; category: string; points: number; prompt: string; answer: string | null };
  buzzQueue: string[];
  lockedOut: string[];
  answeredBy: string | null;
  roster: string[] | null;
  remaining: number;
};
