#!/usr/bin/env node
// Eagle Quest fake class, for trying the host screen on a dev box: N simulated students join a game
// and stay connected. When a clue opens, a few of them buzz in after a short, random delay.
// Press Ctrl+C to make them all leave.
// Usage (from frontend/, which has @microsoft/signalr): node ../scripts/fake-class.cjs <CODE> [students=15] [hubUrl]
const signalR = require(process.env.SIGNALR || require.resolve("@microsoft/signalr", { paths: [process.cwd()] }));
const [rawCode, n, hubArg] = process.argv.slice(2);
if (!rawCode) { console.error("Usage: node ../scripts/fake-class.cjs <CODE> [students=15] [hubUrl]"); process.exit(1); }
const code = rawCode.toUpperCase().replace(/[^A-Z0-9]/g, "");
const N = Number(n || 15);
const hubUrl = hubArg || "http://localhost:5080/hubs/game";
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const students = [];
(async () => {
  for (let i = 0; i < N; i++) {
    const c = new signalR.HubConnectionBuilder().withUrl(hubUrl).withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.None).build();
    const s = { c, id: null, name: null, lastClue: null };
    c.on("state", (st) => {
      if (st.phase === "ended") { console.log("The game ended."); process.exit(0); }
      const clue = st.phase === "clue" && st.current ? st.current.prompt : null;
      if (clue && clue !== s.lastClue) {
        s.lastClue = clue;
        // About a third of the class buzzes, between half a second and four seconds after the clue opens.
        if (Math.random() < 0.35) sleep(500 + Math.random() * 3500).then(() => c.invoke("Buzz", code).catch(() => {}));
      }
    });
    try {
      await c.start();
      const r = await c.invoke("JoinRoom", code, null);
      s.id = r.playerId; s.name = r.name || r.nickname || s.id;
      students.push(s);
      console.log(`joined: ${s.name}`);
    } catch (e) {
      console.error(`student ${i + 1} could not join: ${e.message}`);
    }
    await sleep(300 + Math.random() * 500); // a class trickling in
  }
  console.log(`${students.length}/${N} students are in game ${code}. Press Ctrl+C to have them leave.`);
})();

process.on("SIGINT", async () => {
  console.log("\nStudents leaving…");
  await Promise.all(students.map((s) => s.c.stop().catch(() => {})));
  process.exit(0);
});
