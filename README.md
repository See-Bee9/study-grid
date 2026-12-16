# Eagle Quest

A classroom review game: a grid of categories and point values where players pick a square, see a clue, and give the answer. Built for [jmsgameguides.net](https://jmsgameguides.net).

- **Class game:** the teacher hosts a board from their laptop. Students join on their own laptops with a short game code, are given a random nickname (nobody types a name), see each clue on their screen, and buzz in. The teacher marks answers correct or incorrect. Students wait in a waiting room until the teacher presses Start game; then everyone is shuffled onto the teams (late joiners go to the smallest team). The teacher picks how many teams in the waiting room: 3 by default, anywhere from 2 to 12, or one team per laptop. A buzz counts for the team, and points go to the team.
- **No student accounts:** students never sign in and the site stores nothing about them. Teachers have accounts created from **invite links**: the site admin makes a link on the admin page, emails it to the teacher by hand, and the teacher picks a username and password. Links work once and expire after 7 days. Forgotten passwords get a reset link the same way. No email service or outside login provider is involved.
- **AI assistants (MCP):** teachers can connect Claude (or any MCP client) to build boards from their notes, import questions, and run a live game. See [Connect an AI assistant](#connect-an-ai-assistant-mcp).
- **Board editor:** build boards by hand or paste four columns (`Category | Points | Clue | Answer`) straight from a spreadsheet.

> Original name and look on purpose. This project is not affiliated with any TV game show, and doesn't use any show's name, logo, music, or visual style.

## Stack

| Part | Tech |
| --- | --- |
| `backend/StudyGrid.Api` | ASP.NET Core (.NET 10) minimal API, EF Core + SQLite, SignalR for live games, teacher accounts (PBKDF2 password hashes, HMAC-signed session tokens) |
| `frontend` | Next.js 16 (App Router, React 19), `@microsoft/signalr` |

The teacher's session token lives in an httpOnly cookie. Next.js route `/api/backend/*` forwards calls to the .NET API with it; the host screen gets a two-minute, live-game-only token from `/api/token` to open its SignalR connection. Accounts lock for 15 minutes after 5 wrong passwords, and sign-in is rate limited per IP.

## Run locally

Needs the .NET 10 SDK and Node 22.

```bash
# API on http://localhost:5080
cd backend/StudyGrid.Api
dotnet run

# Web on http://localhost:3000
cd frontend
cp .env.example .env.local
npm install
npm run dev

# First admin account: prints a one-time invite link
cd backend/StudyGrid.Api
dotnet run -- create-admin-invite
```

In Development the API uses a built-in signing key. It refuses to start elsewhere without `Auth:SigningKey`.

## Tests

```bash
cd backend/StudyGrid.Api.Tests
dotnet test
```

The tests start the real API in memory (with its own throwaway SQLite file) and drive live games through the real SignalR client: the host plus a few students. They check that students get small events in order with no gaps in the sequence numbers, that a student who reconnects gets a snapshot of where the game is, that no student message carries another team's score, another team's nicknames or an answer before it's revealed, and that a class joining and buzzing all at once drops nobody.

## Configuration

| Setting (API) | Meaning |
| --- | --- |
| `Auth:SigningKey` | Secret for session tokens, 32+ characters. Generated on the droplet by `provision.sh`; never in the repo. |
| `Auth:PublicUrl` | Site address used in invite links (`https://www.jmsgameguides.net`). |
| `Auth:SessionHours`, `Auth:InviteDays` | Sign-in length (12) and invite-link lifetime (7). |

**No real email addresses or secrets in this repo.** It is public.

## Deploy (shared DigitalOcean droplet)

Deployed like family-dashboard: systemd services behind the droplet's nginx, no Docker. The API listens on `127.0.0.1:5100`, Next.js on `127.0.0.1:3100` (with its own Node 22 under `/opt/study-grid/node`), data in `/var/lib/study-grid`, settings in `/etc/study-grid/{api,web}.env`.

```powershell
# First time (needs the `do-droplet` SSH alias, same as family-dashboard):
./scripts/deploy-droplet.ps1 -Provision -NoPublicCheck
# then once, on the droplet, get the link for the site admin account:
#   sudo study-grid-admin-invite

# Every deploy after that:
./scripts/deploy-droplet.ps1
```

**DNS (Squarespace → Domains → jmsgameguides.net → DNS):** an `A` record for `@` pointing to the droplet's IP and a `CNAME` for `www` pointing to `jmsgameguides.net`. Once DNS resolves, re-run with `-Provision` to get the HTTPS certificate.

## Connect an AI assistant (MCP)

The API serves a [Model Context Protocol](https://modelcontextprotocol.io) server at `/mcp` (Streamable HTTP, stateless). Its 23 tools act as the signed-in teacher:

- **Boards:** `list_boards`, `export_board`, `get_board`, `create_board`, `update_board`, `add_category`, `edit_category`, `edit_clue`, `remove_category`, `delete_board`, `import_questions` (CSV or tab-separated rows: Category, Question, Answer[, Points])
- **Live games:** `start_game` (returns the student code and a host-screen link), `list_games`, `get_game`, `begin_play`, `remove_player`, `open_clue`, `judge_response`, `reveal_answer`, `back_to_board`, `adjust_score`, `end_game`. Changes reach the host screen and students' laptops instantly over SignalR.
- `whoami`

**Sign-in.** Eagle Quest is its own OAuth 2.1 authorization server, following the MCP authorization spec, so it works as a Claude custom connector with no keys to copy:

| Endpoint | Purpose |
| --- | --- |
| `/.well-known/oauth-protected-resource[/mcp]` | Protected resource metadata (RFC 9728); `/mcp` answers 401 with `WWW-Authenticate: Bearer resource_metadata=...` |
| `/.well-known/oauth-authorization-server` | Server metadata (RFC 8414) |
| `/oauth/register` | Dynamic client registration (RFC 7591), public clients only. Redirect URIs must be https or http loopback (any port) |
| `/oauth/authorize` | Approve page (Next.js): teacher logs in, sees the app's name and where it will send them, and presses Allow |
| `/oauth/token` | Authorization code + PKCE S256, and rotating refresh tokens (reusing an old one disconnects the app) |

Access tokens last 1 hour and are bound to the `/mcp` address (RFC 8707); session tokens and MCP tokens aren't accepted in each other's place. Teachers see connected apps on **Account** (click your name) and can disconnect them. The same page makes **personal access tokens** (`sgp_...`, stored hashed) for clients that take a pasted key, e.g. `claude mcp add --transport http study-grid https://<site>/mcp --header "Authorization: Bearer <token>"`. A password reset or a turned-off account ends every app connection and token.

In Claude: **Settings → Connectors → Add custom connector**, address `https://<site>/mcp`. In development, Next.js forwards `/mcp`, `/oauth/token`, `/oauth/register` and `/.well-known/*` to the API; in production nginx routes them.

## Load test

`scripts/fake-class.cjs` fills a game you're hosting with pretend students, to see the host screen with a full class. They stay connected, and a few buzz in on each clue, until you press Ctrl+C. From `frontend/`: `node ../scripts/fake-class.cjs ABC-234 15` (local API by default; pass a hub URL as the third argument for another server).

`scripts/loadtest.cjs` plays a live game with simulated students over SignalR and reports how fast clues and buzzes reach everyone. Run it from `frontend/` (it uses that folder's `@microsoft/signalr`):

```
# students join a game a teacher already started on the site
node ../scripts/loadtest.cjs https://<site>/hubs/game <CODE> 30 6
# or host the game too, with a teacher session token and a board id
node ../scripts/loadtest.cjs http://localhost:5080/hubs/game --host <token> <boardId> 30 10
```

On one CPU, 30 students took about 7% of the core; every clue reached all of them within 5 ms and every buzz showed up within 10 ms. 60 students (the most a game allows) looked the same.

## Project layout

```
backend/StudyGrid.Api
  Auth/        teacher accounts, invite links, session tokens, OAuth server for MCP
  Mcp/         MCP tools for teachers (/mcp)
  Data/        EF Core models (accounts, invites, boards, MCP sign-in); removes the old made-up sample board
  Endpoints/   REST API (/api/auth, /api/me, /api/boards, /api/admin, /api/account)
  Game/        In-memory live rooms + SignalR hub (/hubs/game)
frontend/src
  app/         Pages: home, login, invite, study, host, join, play, board editor, admin, account, oauth/authorize, terms
  lib/         session cookie, API helper, SignalR helper, answer matching
deploy/        droplet scripts (systemd, nginx, provision, activate, admin invite)
scripts/       deploy-droplet.ps1
```

## Known prototype limits

- Live games are held in memory, so restarting the API ends any running class game.
- New tables are added to an existing database at startup (no EF migrations); changing an existing table still needs a fresh database.
- One board per game by design: no second round, final round or wagers. No timers yet.
- Solo study is turned off for now: students have no accounts, so boards (and their answers) are visible to teachers only.

## License

Copyright (C) 2026 See-Bee9.

Eagle Quest is free software under the [GNU Affero General Public License v3.0 or later](LICENSE). You can use, change and share it, but if you run a changed copy for other people over a network, you must offer them its source code under the same license. The site footer links to this repository for that reason.
