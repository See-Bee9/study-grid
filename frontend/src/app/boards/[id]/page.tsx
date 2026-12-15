"use client";

import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, type Board, type BoardContent } from "@/lib/api";

const POINTS = [100, 200, 300, 400, 500];

function emptyBoard(): BoardContent {
  return {
    categories: Array.from({ length: 5 }, (_, i) => ({
      name: `Category ${i + 1}`,
      clues: POINTS.map((points) => ({ points, prompt: "", answer: "" })),
    })),
  };
}

export default function EditBoardPage() {
  const { id } = useParams<{ id: string }>();
  const isNew = id === "new";
  const router = useRouter();
  const [title, setTitle] = useState("");
  const [subject, setSubject] = useState("");
  const [isShared, setIsShared] = useState(false);
  const [content, setContent] = useState<BoardContent | null>(isNew ? emptyBoard() : null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [bulk, setBulk] = useState("");

  useEffect(() => {
    if (isNew) return;
    api<Board>(`/boards/${id}`).then((b) => {
      setTitle(b.title); setSubject(b.subject ?? ""); setIsShared(b.isShared); setContent(b.content);
    }).catch((e) => setError(e.message));
  }, [id, isNew]);

  if (!content) return error ? <p className="error">{error}</p> : <p className="muted">Loading…</p>;

  const update = (fn: (c: BoardContent) => void) => setContent((c) => { const copy = structuredClone(c!); fn(copy); return copy; });

  async function save() {
    setSaving(true);
    setError(null);
    // Drop clues that are completely blank.
    const cleaned: BoardContent = {
      categories: content!.categories.map((c) => ({ ...c, clues: c.clues.filter((cl) => cl.prompt.trim() || cl.answer.trim()) })),
    };
    try {
      const body = { title, subject, isShared, content: cleaned };
      const saved = isNew ? await api<Board>("/boards", { method: "POST", body }) : await api<Board>(`/boards/${id}`, { method: "PUT", body });
      router.push(`/study/${saved.id}`);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  }

  async function remove() {
    if (!confirm("Delete this board?")) return;
    await api(`/boards/${id}`, { method: "DELETE" });
    router.push("/");
  }

  /** Paste rows of: Category <tab or |> Points <tab or |> Clue <tab or |> Answer (e.g. copied from a spreadsheet). */
  function importBulk() {
    const cats = new Map<string, { points: number; prompt: string; answer: string }[]>();
    for (const line of bulk.split(/\r?\n/)) {
      const parts = line.split(/\t|\|/).map((s) => s.trim());
      if (parts.length < 4 || !parts[0] || isNaN(Number(parts[1]))) continue;
      const [cat, pts, prompt, ...answer] = parts;
      if (!cats.has(cat)) cats.set(cat, []);
      cats.get(cat)!.push({ points: Number(pts), prompt, answer: answer.join(" ") });
    }
    if (cats.size === 0) { setError("Couldn't read any rows. Use: Category | Points | Clue | Answer"); return; }
    setContent({ categories: [...cats].map(([name, clues]) => ({ name, clues: clues.sort((a, b) => a.points - b.points) })) });
    setBulk("");
    setError(null);
  }

  /** Load a board from a JSON file: { title, subject?, categories: [{ name, clues: [{ value|points, question|prompt, answer }] }] } */
  async function importJson(file: File) {
    try {
      const data = JSON.parse(await file.text());
      type RawClue = { value?: number; points?: number; question?: string; prompt?: string; clue?: string; answer?: string };
      const categories = (data.categories ?? []).map((c: { name?: string; title?: string; clues?: RawClue[] }) => ({
        name: String(c.name ?? c.title ?? ""),
        clues: (c.clues ?? []).map((cl, i) => ({
          points: Number(cl.points ?? cl.value ?? (i + 1) * 100),
          prompt: String(cl.prompt ?? cl.question ?? cl.clue ?? ""),
          answer: String(cl.answer ?? ""),
        })),
      }));
      if (categories.length === 0) throw new Error("No categories found in that file.");
      if (data.title && !title) setTitle(String(data.title));
      if (data.subject && !subject) setSubject(String(data.subject));
      setContent({ categories });
      setError(null);
    } catch (e) {
      setError(`Couldn't import that file: ${(e as Error).message}`);
    }
  }

  return (
    <div className="stack" style={{ gap: 18 }}>
      <h1>{isNew ? "New board" : "Edit board"}</h1>
      <div className="card stack">
        <div className="row" style={{ alignItems: "flex-start" }}>
          <div style={{ flex: 2, minWidth: 240 }}><label>Title</label><input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Unit 4 Review" /></div>
          <div style={{ flex: 1, minWidth: 160 }}><label>Subject</label><input value={subject} onChange={(e) => setSubject(e.target.value)} placeholder="Science" /></div>
        </div>
        <label style={{ display: "flex", gap: 8, alignItems: "center", fontWeight: 600 }}>
          <input type="checkbox" checked={isShared} onChange={(e) => setIsShared(e.target.checked)} style={{ width: "auto" }} />
          Share with everyone who has access (students can study it on their own)
        </label>
      </div>

      <details className="card">
        <summary style={{ fontWeight: 700, cursor: "pointer" }}>Import from a spreadsheet or JSON file</summary>
        <p className="muted">One clue per line: <code>Category | Points | Clue | Answer</code> (tabs work too, so you can copy four columns from Sheets or Excel). This replaces the board below.</p>
        <textarea rows={6} value={bulk} onChange={(e) => setBulk(e.target.value)} placeholder={"Fractions | 100 | 1/2 + 1/4 = ? | 3/4"} />
        <button className="btn small secondary" style={{ marginTop: 8 }} onClick={importBulk}>Import rows</button>
        <p className="muted" style={{ marginBottom: 6 }}>Or load a JSON file with <code>title</code> and <code>categories</code> (each with <code>name</code> and <code>clues</code> of <code>value</code>, <code>question</code>, <code>answer</code>):</p>
        <input type="file" accept=".json,application/json" onChange={(e) => { const f = e.target.files?.[0]; if (f) importJson(f); e.target.value = ""; }} />
      </details>

      {content.categories.map((cat, ci) => (
        <div key={ci} className="card stack">
          <div className="cat-head">
            <span className="num">{ci + 1}</span>
            <input value={cat.name} aria-label="Category name" onChange={(e) => update((c) => { c.categories[ci].name = e.target.value; })} />
            <button className="btn small ghost" onClick={() => update((c) => { c.categories.splice(ci, 1); })}>Remove category</button>
          </div>
          <div className="clue-grid">
            <div className="head">Points</div><div className="head">Clue</div><div className="head answer-head">Answer</div><div />
            {cat.clues.map((cl, i) => [
              <input key={`p${i}`} type="number" aria-label="Points" value={cl.points} onChange={(e) => update((c) => { c.categories[ci].clues[i].points = Number(e.target.value); })} />,
              <textarea key={`q${i}`} rows={1} aria-label="Clue" value={cl.prompt} onChange={(e) => update((c) => { c.categories[ci].clues[i].prompt = e.target.value; })} placeholder="Clue shown to players" />,
              <textarea key={`a${i}`} rows={1} aria-label="Answer" className="answer-cell" value={cl.answer} onChange={(e) => update((c) => { c.categories[ci].clues[i].answer = e.target.value; })} placeholder="Answer" />,
              <button key={`x${i}`} className="btn small ghost" title="Remove clue" style={{ height: 42 }} onClick={() => update((c) => { c.categories[ci].clues.splice(i, 1); })}>×</button>,
            ])}
          </div>
          <div><button className="btn small ghost" onClick={() => update((c) => {
            const clues = c.categories[ci].clues;
            clues.push({ points: (clues.at(-1)?.points ?? 0) + 100, prompt: "", answer: "" });
          })}>+ Clue</button></div>
        </div>
      ))}

      <div className="row">
        <button className="btn ghost" onClick={() => update((c) => { c.categories.push({ name: `Category ${c.categories.length + 1}`, clues: POINTS.map((points) => ({ points, prompt: "", answer: "" })) }); })}>+ Category</button>
      </div>
      {error && <p className="error">{error}</p>}
      <div className="save-bar">
        <button className="btn" onClick={save} disabled={saving}>{saving ? "Saving…" : "Save board"}</button>
        <button className="btn ghost" onClick={() => router.push("/")}>Cancel</button>
        {!isNew && <button className="btn bad" onClick={remove}>Delete</button>}
      </div>
    </div>
  );
}
