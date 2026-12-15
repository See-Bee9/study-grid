/**
 * Sends browser-side errors to the server log (via /api/log), in small batches.
 * Catches window errors, unhandled promise rejections and console.error / console.warn.
 */
type Entry = { level: "error" | "warn" | "info"; message: string; stack?: string; url: string; time: string };

const queue: Entry[] = [];
let timer: ReturnType<typeof setTimeout> | null = null;
let sentThisMinute = 0;
let installed = false;
const MAX_PER_MINUTE = 30;
let lastMessage = "";

/** Browser name and major version only ("Chrome 131"): enough to chase a bug, not enough to tell devices apart. */
function browserFamily() {
  const ua = navigator.userAgent;
  for (const name of ["Edg", "Firefox", "Chrome", "Version"]) {
    const m = ua.match(new RegExp(`${name}/(\\d+)`));
    if (m) return `${name === "Edg" ? "Edge" : name === "Version" ? "Safari" : name} ${m[1]}`;
  }
  return "other";
}

/** The page the error happened on, without the query string and without the game code. */
function pagePath() {
  return location.pathname.replace(/^\/play\/[^/]+/, "/play/[code]");
}

function flush() {
  timer = null;
  if (queue.length === 0) return;
  const entries = queue.splice(0, 20);
  const body = JSON.stringify({ entries, userAgent: browserFamily() });
  // sendBeacon survives page unloads; fall back to fetch.
  const sent = navigator.sendBeacon?.("/api/log", new Blob([body], { type: "application/json" }));
  if (!sent) fetch("/api/log", { method: "POST", body, headers: { "Content-Type": "application/json" }, keepalive: true }).catch(() => {});
  if (queue.length) timer = setTimeout(flush, 2000);
}

function stringify(arg: unknown): string {
  if (arg instanceof Error) return `${arg.name}: ${arg.message}`;
  if (typeof arg === "string") return arg;
  try { return JSON.stringify(arg); } catch { return String(arg); }
}

export function logToServer(level: Entry["level"], message: string, stack?: string) {
  if (typeof window === "undefined") return;
  // Drop exact repeats in a row and cap the rate so a render loop can't flood the log.
  if (message === lastMessage) return;
  lastMessage = message;
  if (sentThisMinute >= MAX_PER_MINUTE) return;
  sentThisMinute++;
  queue.push({ level, message: message.slice(0, 2000), stack: stack?.slice(0, 2000), url: pagePath(), time: new Date().toISOString() });
  if (!timer) timer = setTimeout(flush, 1000);
}

export function installClientLogging() {
  if (installed || typeof window === "undefined") return;
  installed = true;
  setInterval(() => { sentThisMinute = 0; }, 60_000);

  window.addEventListener("error", (e) => {
    logToServer("error", e.message || "Script error", e.error instanceof Error ? e.error.stack : `${e.filename}:${e.lineno}:${e.colno}`);
  });
  window.addEventListener("unhandledrejection", (e) => {
    const r = e.reason;
    logToServer("error", `Unhandled promise rejection: ${stringify(r)}`, r instanceof Error ? r.stack : undefined);
  });

  for (const level of ["error", "warn"] as const) {
    const original = console[level].bind(console);
    console[level] = (...args: unknown[]) => {
      original(...args);
      const err = args.find((a): a is Error => a instanceof Error);
      logToServer(level, args.map(stringify).join(" "), err?.stack);
    };
  }
  window.addEventListener("pagehide", flush);
}
