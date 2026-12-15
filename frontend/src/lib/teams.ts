/** Fixed team colors, by team order (Team 1, 2, 3). Chosen to stand apart from the blue board and gold points. */
export const TEAM_COLORS = ["#f97316", "#a855f7", "#14b8a6"] as const;

export const teamColor = (index: number) => TEAM_COLORS[index % TEAM_COLORS.length];
