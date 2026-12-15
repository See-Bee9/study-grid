"use client";

import { teamColor } from "@/lib/teams";

type Team = { id: string; name: string; score: number };

const ROW = 44; // px per row; rows slide to their new place when the order changes

/**
 * A small standings box: teams sorted by score. Each row is placed by its rank and moves there with a
 * transition, so a change in the lead slides instead of jumping. Teams are passed in their fixed order.
 */
export default function Standings({ teams }: { teams: Team[] }) {
  const order = [...teams].map((t, i) => ({ ...t, color: teamColor(i), index: i }))
    .sort((a, b) => b.score - a.score || a.index - b.index);
  const rank = new Map(order.map((t, i) => [t.id, i]));
  return (
    <div className="standings" style={{ height: teams.length * ROW }} aria-label="Standings">
      {teams.map((t, i) => {
        const r = rank.get(t.id)!;
        return (
          <div key={t.id} className="standing" style={{ transform: `translateY(${r * ROW}px)`, borderLeftColor: teamColor(i) }}>
            <span className="place">{r + 1}</span>
            <span className="dot" style={{ background: teamColor(i) }} />
            <span className="nm">{t.name}</span>
            <span className="sc">{t.score}</span>
          </div>
        );
      })}
    </div>
  );
}
