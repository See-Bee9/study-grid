#!/usr/bin/env node
// Study Grid load test: N simulated students join one live game over SignalR, watch clues and buzz.
// Usage: node loadtest.cjs <hubUrl> <roomCode|--host token boardId> [students=30] [rounds=8]
const signalR = require(process.env.SIGNALR || require.resolve("@microsoft/signalr", { paths: [process.cwd()] }));
const [hubUrl, a2, a3, a4, a5, a6] = process.argv.slice(2);
const hosting = a2 === "--host";
const N = Number((hosting ? a5 : a3) || 30), ROUNDS = Number((hosting ? a6 : a4) || 8);
const names = Array.from({ length: N }, (_, i) => "Student " + "ABCDEFGHIJKLMNOPQRSTUVWXYZ"[i % 26] + (i >= 26 ? "abcdefghij"[Math.floor(i / 26)] : ""));
const pct = (arr, p) => { const s = [...arr].sort((x, y) => x - y); return s.length ? s[Math.min(s.length - 1, Math.floor(p * s.length))].toFixed(0) : "-"; };
const stats = (label, arr) => console.log(`${label}: n=${arr.length} median ${pct(arr, .5)} ms, 95% ${pct(arr, .95)} ms, worst ${pct(arr, 1)} ms`);
const build = (token) => new signalR.HubConnectionBuilder().withUrl(hubUrl, token ? { accessTokenFactory: () => token } : {})
  .configureLogging(signalR.LogLevel.Error).build();

(async () => {
  let code = a2, host = null;
  if (hosting) {
    host = build(a3); await host.start();
    code = (await host.invoke("CreateRoom", Number(a4))).code;
    console.log("hosting game", code);
  }
  const students = [], joinMs = [], buzzMs = [], fanout = [], errors = [];
  let openedAt = 0;
  await Promise.all(names.map(async (name, i) => {
    await new Promise((r) => setTimeout(r, i * 30)); // a class trickling in over ~1 s
    const c = build(); const s = { c, name, id: null, pendingBuzz: null, seenClue: null };
    c.on("state", (st) => {
      if (st.phase === "clue" && st.current && s.seenClue !== st.current.prompt) { s.seenClue = st.current.prompt; if (openedAt) fanout.push(Date.now() - openedAt); }
      if (s.pendingBuzz && st.buzzQueue.includes(s.id)) { buzzMs.push(Date.now() - s.pendingBuzz); s.pendingBuzz = null; }
    });
    c.onclose((e) => e && errors.push("closed: " + e.message));
    const t = Date.now();
    try { await c.start(); const r = await c.invoke("JoinRoom", code, name, null); s.id = r.playerId; joinMs.push(Date.now() - t); students.push(s); }
    catch (e) { errors.push(name + ": " + e.message); }
  }));
  console.log(`${students.length}/${N} students joined`);
  stats("Join (connect + join)", joinMs);

  for (let round = 0; round < ROUNDS; round++) {
    if (host) { openedAt = Date.now(); await host.invoke("OpenClue", code, round % 5, Math.floor(round / 5) % 5); }
    else { await new Promise((r) => setTimeout(r, 4000)); } // real game: the teacher opens clues
    await new Promise((r) => setTimeout(r, 300));
    // everyone buzzes within ~1.5 s, like a real class
    await Promise.all(students.map(async (s) => {
      await new Promise((r) => setTimeout(r, Math.random() * 1500));
      s.pendingBuzz = Date.now();
      try { await s.c.invoke("Buzz", code); } catch (e) { errors.push("buzz: " + e.message); }
    }));
    await new Promise((r) => setTimeout(r, 1500));
    if (host) {
      const st = await new Promise((res) => { host.on("state", function h(x) { host.off("state", h); res(x); }); host.invoke("Reveal", code); });
      if (st.buzzQueue?.[0]) await host.invoke("AdjustScore", code, st.buzzQueue[0], 100);
      openedAt = 0; await host.invoke("BackToBoard", code);
    }
    process.stdout.write(`round ${round + 1} `);
  }
  console.log();
  stats("Clue reaches every student", fanout);
  stats("Buzz shows up in queue", buzzMs);
  console.log("errors:", errors.length ? errors.slice(0, 5) : "none");
  if (host) await host.invoke("EndGame", code);
  await Promise.all(students.map((s) => s.c.stop())); if (host) await host.stop();
  process.exit(0);
})();
