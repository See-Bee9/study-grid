#!/usr/bin/env node
// Adds made-up sample boards (scripts/dev-boards.json) to a LOCAL dev account, for trying the UI.
// Never use on the live site: real boards must come from a teacher's own material.
// Usage: node scripts/add-dev-boards.cjs <username> <password> [apiUrl=http://localhost:5080]
const [user, pass, api = "http://localhost:5080"] = process.argv.slice(2);
if (!user || !pass) { console.error("Usage: node scripts/add-dev-boards.cjs <username> <password> [apiUrl]"); process.exit(1); }
if (!/^https?:\/\/(localhost|127\.0\.0\.1)(:\d+)?$/.test(api)) { console.error("Local dev only."); process.exit(1); }
const boards = require("./dev-boards.json");
(async () => {
  const login = await fetch(`${api}/api/auth/login`, { method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify({ username: user, password: pass }) });
  if (!login.ok) throw new Error(`Sign-in failed (${login.status})`);
  const { token } = await login.json();
  for (const b of boards) {
    const r = await fetch(`${api}/api/boards`, { method: "POST", headers: { "content-type": "application/json", authorization: `Bearer ${token}` }, body: JSON.stringify(b) });
    console.log(r.ok ? `added: ${b.title}` : `failed (${r.status}): ${b.title}`);
  }
})().catch((e) => { console.error(e.message); process.exit(1); });
