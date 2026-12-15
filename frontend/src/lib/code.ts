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
