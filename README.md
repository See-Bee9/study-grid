# Study Grid

A classroom review game: a grid of categories and point values where players pick a square, see a clue, and give the answer. Built for [jmsgameguides.net](https://jmsgameguides.net).

- **Solo study:** students work through a board on their own, type answers (checked leniently, and they can override), and get a "review what you missed" list at the end.
- **Class game:** the teacher hosts a board on the projector. Students join on their phones with a short game code and buzz in; the teacher marks answers correct or incorrect. Teams without devices can be added and scored by hand.
- **School accounts only:** everyone signs in with Auth0, and only verified `@ortn.edu` accounts get in (checked by an Auth0 Action *and* again by the API). Teachers on an allow-list create boards and run games; everyone else is a student. Site admins, listed by email in config, manage the teacher list.
- **Board editor:** build boards by hand or paste four columns (`Category | Points | Clue | Answer`) straight from a spreadsheet.

> Original name and look on purpose. This project is not affiliated with any TV game show, and doesn't use any show's name, logo, music, or visual style.

## Stack

| Part | Tech |
| --- | --- |
| `backend/StudyGrid.Api` | ASP.NET Core (.NET 10) minimal API, EF Core + SQLite, SignalR for live games, Auth0 JWT validation |
| `frontend` | Next.js 16 (App Router, React 19), `@auth0/nextjs-auth0` v4, `@microsoft/signalr` |

The browser never holds an API token for normal requests: Next.js route `/api/backend/*` forwards calls to the .NET API with the user's Auth0 access token. The live-game host screen gets a short-lived token from `/api/token` to open its SignalR connection.

## Run locally

Needs the .NET 10 SDK and Node 22.

```bash
# API on http://localhost:5080
cd backend/StudyGrid.Api
dotnet run

# Web on http://localhost:3000
cd frontend
cp .env.example .env.local   # leave AUTH0_DOMAIN empty for local dev
npm install
npm run dev
```

With `AUTH0_DOMAIN` empty, both apps use a **developer login** (type any email). In Development the allowed domain is `example.edu`: `teacher@example.edu` is a teacher, `admin@example.com` is an admin, other `@example.edu` addresses are students, and anything else is refused. The API refuses to start outside Development without Auth0 configured.

## Configuration

| Setting (API) | Meaning |
| --- | --- |
| `Access:AllowedDomains` | Email domains allowed in (default `ortn.edu`). Required. |
| `Access:TeacherEmails` | Teachers added to the allow-list at startup. More are added on the admin page. |

**No real email addresses in this repo.** It is public, so real teacher and admin addresses are set only in `/etc/study-grid/api.env` on the droplet (or added on the admin page), never in `appsettings*.json`.
| `Access:AdminEmails` | Site admins; the only addresses allowed from outside the school domain. |
| `Auth0:Domain`, `Auth0:Audience` | Auth0 tenant and API identifier (`https://jmsgameguides.net/api`). |

## Auth0 setup

The tenant is shared with obxbeachbirds, so everything Study Grid adds is scoped to its own application.

1. **API:** identifier `https://jmsgameguides.net/api`, RS256.
2. **Application** (Regular Web Application, client `zPMPiZO8LNqXCmi196ev2melODaHkWdb`):
   - Allowed Callback URLs: `https://jmsgameguides.net/auth/callback, http://localhost:3000/auth/callback`
   - Allowed Logout URLs: `https://jmsgameguides.net, http://localhost:3000`
   - Connections: only the school's connection (Microsoft/Azure AD or Google Workspace), or passwordless email as a last resort. Turn off the family connections for this app.
3. **Action:** create a post-login Action from [`deploy/auth0/study-grid-post-login.js`](deploy/auth0/study-grid-post-login.js) with secrets `STUDY_GRID_CLIENT_IDS` (the client id above), `ALLOWED_DOMAINS` (`ortn.edu`), `ADMIN_EMAILS`, and add it to the Login flow. It does nothing for other applications.

## Deploy (shared DigitalOcean droplet)

Deployed like family-dashboard: systemd services behind the droplet's nginx, no Docker. The API listens on `127.0.0.1:5100`, Next.js on `127.0.0.1:3100` (with its own Node 22 under `/opt/study-grid/node`), data in `/var/lib/study-grid`, settings in `/etc/study-grid/{api,web}.env`.

```powershell
# First time (needs the `do-droplet` SSH alias, same as family-dashboard):
./scripts/deploy-droplet.ps1 -Provision -NoPublicCheck
# then on the droplet: put AUTH0_CLIENT_SECRET in /etc/study-grid/web.env, add the admin and first teacher emails to api.env,
# and `systemctl restart study-grid-api study-grid-web`

# Every deploy after that:
./scripts/deploy-droplet.ps1
```

**DNS (Squarespace → Domains → jmsgameguides.net → DNS):** an `A` record for `@` pointing to the droplet's IP and a `CNAME` for `www` pointing to `jmsgameguides.net`. Once DNS resolves, re-run with `-Provision` to get the HTTPS certificate.

## Project layout

```
backend/StudyGrid.Api
  Auth/        Auth0 + dev login, school-domain and role checks
  Data/        EF Core models (users, teacher list, boards) and sample seed
  Endpoints/   REST API (/api/me, /api/boards, /api/admin)
  Game/        In-memory live rooms + SignalR hub (/hubs/game)
frontend/src
  app/         Pages: dashboard, study, host, join, play, board editor, admin, terms
  lib/         Auth0 client, API helper, SignalR helper, answer matching
deploy/        droplet scripts (systemd, nginx, provision, activate) and the Auth0 Action
scripts/       deploy-droplet.ps1
```

## Known prototype limits

- Live games are held in memory, so restarting the API ends any running class game.
- No final-wager round or timers yet.
- Answer checking in solo mode is a lenient text match; students can override it.
