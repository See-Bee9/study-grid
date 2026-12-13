export class ApiError extends Error {
  constructor(public status: number, message: string, public code?: string) {
    super(message);
  }
}

export async function api<T>(path: string, init?: { method?: string; body?: unknown }): Promise<T> {
  const res = await fetch(`/api/backend${path}`, {
    method: init?.method ?? "GET",
    headers: init?.body !== undefined ? { "Content-Type": "application/json" } : undefined,
    body: init?.body !== undefined ? JSON.stringify(init.body) : undefined,
    cache: "no-store",
  });
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  const data = text ? JSON.parse(text) : undefined;
  if (!res.ok) throw new ApiError(res.status, data?.error ?? `Request failed (${res.status})`, data?.error);
  return data as T;
}

export type Clue = { points: number; prompt: string; answer: string };
export type Category = { name: string; clues: Clue[] };
export type BoardContent = { categories: Category[] };
export type BoardSummary = {
  id: number; title: string; subject?: string; ownerName?: string; isShared: boolean; isMine: boolean; categories: number; updatedAt: string;
};
export type Board = { id: number; title: string; subject?: string; ownerName?: string; isShared: boolean; isMine: boolean; content: BoardContent };
export type Role = "student" | "teacher" | "admin";
export type Me = {
  email?: string; name?: string; role: Role;
  access: "allowed" | "wrong_domain" | "email_not_verified";
  allowedDomains: string[];
};
