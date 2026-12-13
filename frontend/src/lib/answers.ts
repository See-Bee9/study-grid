/** Lenient answer matching for solo study. Students can always override the result. */
export function normalize(s: string) {
  return s
    .toLowerCase()
    .normalize("NFD").replace(/[̀-ͯ]/g, "")
    .replace(/\([^)]*\)/g, " ")
    .replace(/[^a-z0-9 ]/g, " ")
    .replace(/\b(the|a|an|what|who|is|are|was|were)\b/g, " ")
    .replace(/\s+/g, " ")
    .trim();
}

function distance(a: string, b: string) {
  const dp = Array.from({ length: a.length + 1 }, (_, i) => [i, ...Array(b.length).fill(0)]);
  for (let j = 1; j <= b.length; j++) dp[0][j] = j;
  for (let i = 1; i <= a.length; i++)
    for (let j = 1; j <= b.length; j++)
      dp[i][j] = Math.min(dp[i - 1][j] + 1, dp[i][j - 1] + 1, dp[i - 1][j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
  return dp[a.length][b.length];
}

export function isProbablyCorrect(guess: string, answer: string) {
  const g = normalize(guess);
  if (!g) return false;
  // Accept any of several answers separated by "/" or ";" or " or ".
  return answer.split(/\/|;|\bor\b/i).map(normalize).filter(Boolean).some((a) => {
    if (g === a) return true;
    if (a.length >= 4 && (a.includes(g) && g.length >= a.length * 0.6)) return true;
    if (g.includes(a) && a.length >= 3) return true;
    return distance(g, a) <= Math.max(1, Math.floor(a.length / 6));
  });
}
