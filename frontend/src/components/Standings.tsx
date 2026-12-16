"use client";

type Seat = { id: string; name: string; score: number };

/**
 * A small standings box: the top laptops by score. Each row is placed by its rank and moves there with a
 * transition, so a change in the lead slides instead of jumping. Players are passed in their fixed order.
 */
export default function Standings({ players }: { players: Seat[] }) {
  const order = players.map((p, index) => ({ ...p, index })).sort((a, b) => b.score - a.score || a.index - b.index);
  const top = order.slice(0, Standings.LIMIT);
  const rank = new Map(top.map((p, i) => [p.id, i]));
  const ROW = top.length > 6 ? 30 : 44; // tighter rows once there are many
  // Rows are rendered in the fixed order (stable keys) and moved to their rank, so they slide.
  const shown = players.filter((p) => rank.has(p.id));
  return (
    <div className={`standings ${top.length > 6 ? "compact" : ""}`} style={{ height: top.length * ROW }} aria-label="Standings">
      {shown.map((p) => {
        const r = rank.get(p.id)!;
        return (
          <div key={p.id} className="standing" style={{ transform: `translateY(${r * ROW}px)` }}>
            <span className="place">{order.findIndex((o) => o.score === p.score) + 1}</span>
            <span className="nm">{p.name}</span>
            <span className="sc">{p.score}</span>
          </div>
        );
      })}
    </div>
  );
}

/** How many rows the box shows. */
Standings.LIMIT = 10;
