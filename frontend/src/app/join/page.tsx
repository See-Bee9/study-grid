"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { CODE_LENGTH, cleanCode, showCode } from "@/lib/code";

export default function JoinPage() {
  const router = useRouter();
  const [code, setCode] = useState("");
  return (
    <div className="card narrow">
      <div className="eyebrow">Class game</div>
      <h2 style={{ marginTop: 6 }}>Join your class</h2>
      <p className="muted">Enter the code on your teacher&apos;s screen. No account needed.</p>
      <form className="stack" onSubmit={(e) => { e.preventDefault(); if (cleanCode(code).length === CODE_LENGTH) router.push(`/play/${cleanCode(code)}`); }}>
        <div>
          <label htmlFor="code">Game code</label>
          <input id="code" className="code-input" value={code} onChange={(e) => setCode(showCode(e.target.value))} placeholder="ABC-234" maxLength={CODE_LENGTH + 1} spellCheck={false} autoCapitalize="characters" autoFocus autoComplete="off" />
        </div>
        <button className="btn block" disabled={cleanCode(code).length !== CODE_LENGTH}>Join game</button>
      </form>
    </div>
  );
}
