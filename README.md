# Study Grid

A classroom review game: a grid of categories and point values where players pick a square, see a clue, and give the answer. Built for [jmsgameguides.net](https://jmsgameguides.net).

- **Solo study:** students work through a board on their own, type answers (checked leniently, and they can override), and get a "review what you missed" list at the end.
- **Class game:** the teacher hosts a board on the projector. Students join on their phones with a short game code and buzz in; the teacher marks answers correct or incorrect. Teams without devices can be added and scored by hand.
- **Access control:** everyone logs in with Auth0. New accounts can't see anything until they redeem an invite code (or an admin approves them). Students joining a live class game only need the game code, which exists only while the game runs.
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

With `AUTH0_DOMAIN` empty, both apps use a **developer login** (type any email; `admin@example.com` is an admin in Development). The API refuses to start outside Development without Auth0 configured.

Try it: log in as `admin@example.com`, open **Invites & users**, create a code, then log in as another email in a private window and redeem it. A sample science board is seeded on first run.

## Auth0 setup

1. **Create an API** (Applications → APIs): Identifier `https://api.jmsgameguides.net` (any URI works, it is just a name). Signing algorithm RS256.
2. **Create an application** of type *Regular Web Application*:
   - Allowed Callback URLs: `https://jmsgameguides.net/auth/callback, http://localhost:3000/auth/callback`
   - Allowed Logout URLs: `https://jmsgameguides.net, http://localhost:3000`
   - Allowed Web Origins: `https://jmsgameguides.net, http://localhost:3000`
3. Under the API's *Machine to Machine / Application Access*, allow the application to request user tokens for the API (default for first-party apps).
4. Optional bot reduction: disable sign-ups you don't need under Authentication → Database, enable Bot Detection under Security → Attack Protection.
5. Fill in `frontend/.env.local` (local) or `deploy/web.env` + `deploy/api.env` (droplet) from the `.example` files.

## Deploy (DigitalOcean droplet, alongside other sites)

The app runs as two containers bound to localhost (`127.0.0.1:3180` web, `127.0.0.1:5180` API) behind the droplet's nginx, so it doesn't clash with other sites already on the box.

```bash
git clone https://github.com/See-Bee9/study-grid.git && cd study-grid
cp deploy/api.env.example deploy/api.env   # fill in
cp deploy/web.env.example deploy/web.env   # fill in
docker compose up -d --build
sudo cp deploy/nginx-jmsgameguides.conf /etc/nginx/sites-available/jmsgameguides.net
sudo ln -s ../sites-available/jmsgameguides.net /etc/nginx/sites-enabled/
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d jmsgameguides.net -d www.jmsgameguides.net
```

**DNS (Squarespace → Domains → jmsgameguides.net → DNS):** add an `A` record for `@` pointing to the droplet's IP, and a `CNAME` for `www` pointing to `jmsgameguides.net`. Remove Squarespace's default parking records for `@`/`www` first.

The SQLite database lives in the `studygrid-data` Docker volume. Back it up with
`docker compose cp api:/data/studygrid.db ./backup.db`.

## Project layout

```
backend/StudyGrid.Api
  Auth/        Auth0 + dev login, user records, access filters
  Data/        EF Core models (users, invite codes, boards) and sample seed
  Endpoints/   REST API (/api/me, /api/boards, /api/admin)
  Game/        In-memory live rooms + SignalR hub (/hubs/game)
frontend/src
  app/         Pages: dashboard, study, host, join, play, board editor, admin
  lib/         Auth0 client, API helper, SignalR helper, answer matching
deploy/        nginx config and env templates
```

## Known prototype limits

- Live games are held in memory, so restarting the API ends any running class game.
- No final-wager round or timers yet.
- Answer checking in solo mode is a lenient text match; students can override it.
