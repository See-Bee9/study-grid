"use client";

type Props = {
  categories: { name: string; clues: { points: number; used: boolean }[] }[];
  onPick?: (cat: number, clue: number) => void;
};

/** The category-by-points grid used by solo study, the host screen and the projector window. */
export default function BoardGrid({ categories, onPick }: Props) {
  const rows = Math.max(0, ...categories.map((c) => c.clues.length));
  return (
    <div className="board-wrap">
    <div className="board" style={{ gridTemplateColumns: `repeat(${categories.length}, minmax(0, 1fr))` }}>
      {categories.map((c, ci) => <div key={`h${ci}`} className="cat">{c.name}</div>)}
      {Array.from({ length: rows }).flatMap((_, ri) =>
        categories.map((c, ci) => {
          const clue = c.clues[ri];
          if (!clue) return <div key={`${ci}-${ri}`} className="empty" />;
          return (
            <button key={`${ci}-${ri}`} className={`tile ${onPick ? "" : "readonly"} ${clue.used ? "used" : ""}`} disabled={clue.used || !onPick} onClick={() => onPick?.(ci, ri)}>
              {clue.points}
            </button>
          );
        }),
      )}
    </div>
    </div>
  );
}
