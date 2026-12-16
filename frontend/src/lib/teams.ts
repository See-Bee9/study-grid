/**
 * Fixed team colors, by team order (Team 1, 2, 3, …), enough for the most teams a game can have (12).
 * Chosen to stand apart from the blue board and gold points, and from each other side by side.
 */
export const TEAM_COLORS = [
  "#f97316", // orange
  "#a855f7", // purple
  "#14b8a6", // teal
  "#e11d48", // red
  "#16a34a", // green
  "#db2777", // pink
  "#0891b2", // cyan
  "#92400e", // brown
  "#65a30d", // lime
  "#6366f1", // indigo
  "#c026d3", // magenta
  "#475569", // slate
] as const;

/** The game's limits, matching the server (Room.MinTeams / MaxTeams / DefaultTeams). */
export const MIN_TEAMS = 2;
export const MAX_TEAMS = 12;

export const teamColor = (index: number) => TEAM_COLORS[index % TEAM_COLORS.length];
