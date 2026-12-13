"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";

export default function JoinPage() {
  const router = useRouter();
  const [code, setCode] = useState("");
  return (
    <div className="card narrow">
      <div className="eyebrow">Class game</div>
      <h2 style={{ marginTop: 6 }}>Join your class</h2>
      <p className="muted">Enter the code on your teacher&apos;s screen. You&apos;ll sign in with your school account if you haven&apos;t already.</p>
      <form className="stack" onSubmit={(e) => { e.preventDefault(); if (code.trim()) router.push(`/play/${code.trim().toUpperCase()}`); }}>
        <div>
          <label htmlFor="code">Game code</label>
          <input id="code" className="code-input" value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder="ABCDE" maxLength={8} autoFocus autoComplete="off" />
        </div>
        <button className="btn block" disabled={!code.trim()}>Join game</button>
      </form>
    </div>
  );
}
