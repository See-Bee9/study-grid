"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";

export default function JoinPage() {
  const router = useRouter();
  const [code, setCode] = useState("");
  return (
    <div className="card" style={{ maxWidth: 420, margin: "40px auto" }}>
      <h2>Join a class game</h2>
      <p className="muted">Enter the code your teacher gives you. You&apos;ll sign in with your school account if you haven&apos;t already.</p>
      <form className="stack" onSubmit={(e) => { e.preventDefault(); if (code.trim()) router.push(`/play/${code.trim().toUpperCase()}`); }}>
        <input value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder="Game code" maxLength={8}
          style={{ fontSize: "1.6rem", letterSpacing: 4, textAlign: "center" }} autoFocus />
        <button className="btn" disabled={!code.trim()}>Next</button>
      </form>
    </div>
  );
}
