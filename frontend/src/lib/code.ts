/** Game codes are six characters, shown and typed as ABC-234. The dash is only for reading. */
export const CODE_LENGTH = 6;

/** What was typed, reduced to the bare code: upper case, no dash or spaces. */
export function cleanCode(typed: string) {
  return typed.toUpperCase().replace(/[^A-Z0-9]/g, "").slice(0, CODE_LENGTH);
}

/** The code as people read it: ABC-234. */
export function showCode(code: string) {
  const c = cleanCode(code);
  return c.length > 3 ? `${c.slice(0, 3)}-${c.slice(3)}` : c;
}

/** The letters and digits a game code can use (no 0/O/1/I), matching the server. */
export const CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

/** True when the text is a whole game code, typed any way: abc123, ABC-123, abc-123. */
export function isCode(typed: string) {
  const bare = typed.toUpperCase().replace(/[\s-]/g, "");
  return bare.length === CODE_LENGTH && [...bare].every((ch) => CODE_ALPHABET.includes(ch));
}
