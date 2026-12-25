# Reciplex Development Guide

## Repository Structure

**Backend (.NET 11):**
- `src/Reciplex.Server.Host` — ASP.NET Core app; entry point `Program.cs`
- `src/Reciplex.Server.Database` — EF Core + SQLite data layer and migrations
- `src/Reciplex.Server.Meilisearch` — Hand-rolled search index client (not the official SDK)
- `src/Reciplex.Server.SearchExporter` — Background services syncing SQLite → Meilisearch
- `src/Reciplex.Server.Abstractions` — Shared interfaces (`IRunBeforeAppStartup`, etc.)

**Tests (xUnit + FakeItEasy):**
- `src/Tests.Reciplex.Server.Database` — repository and DbContext tests against in-memory SQLite
- `src/Tests.Reciplex.Server.Meilisearch` — `MeilisearchClient` tests against a stub `HttpMessageHandler`

**Frontend (React 19 + Vite 8):**
- `src/Reciplex.Client.Spa` — SPA with MUI 9, React Router 8, TanStack Query 5, Zustand, React Hook Form
- Vite dev server proxies `/api` → `http://localhost:1993`

Solution file: `reciplex.sln` at repo root.

## Build & Run

### Backend
```bash
dotnet build reciplex.sln
dotnet test reciplex.sln
dotnet run --project src/Reciplex.Server.Host   # dev port 1993
```

The Host parses custom CLI args in `Program.cs`:
- `-R` — clear all config sources (must come before `-C`/`-c`/`-E`)
- `-c <path>` / `-C <path>` — add optional / mandatory JSON config file
- `-E` — enable `RCX_`-prefixed environment variables
- `--noArgs` — skip custom arg parsing (required for EF commands)
- `--migrate` — apply all pending EF Core migrations to the SQLite database, then exit (stop the server first)
- `--reset-search-export` — reset all search-export tracking rows so the index is rebuilt on next start, then exit (stop the server first; rows for deleted recipes/books stay queued for deletion)
- `--reset-search-index` — drop the Meilisearch index (honoring `IndexPrefix`), wait for the deletion to finish, then run the same tracking reset, then exit (stop the server first; aborts without touching tracking if the drop fails)

### Frontend
```bash
cd src/Reciplex.Client.Spa
yarn install    # Yarn 4: run `corepack enable` first
yarn dev        # port 5173, proxies /api to 1993
yarn build
yarn preview
```

### Database Migrations
Use these flags for every EF command (`list`, `add`, `remove`, `database update`):

```bash
dotnet ef migrations add MigrationName \
  --project src/Reciplex.Server.Database \
  --startup-project src/Reciplex.Server.Host \
  -- --noArgs
```

`-- --noArgs` is required: the app's arg parser exits on design-time args like `--applicationName`.

## Configuration

`src/Reciplex.Server.Host/appsettings.Development.json` describes a fully local stack (PocketID OIDC on `:1411`, SQLite at `./bin/recipe-book.db`, Meilisearch on `:7700`, VictoriaMetrics on `:8428`). These are defaults, not requirements — Development also honors `dotnet user-secrets` (the Host declares a `UserSecretsId`), `-c`/`-C` files, and `-E` env vars. Never commit personal OIDC/secret overrides.

Production: supply config via `-C /path/to/config.json` or mount it at `/etc/opt/reciplex/appsettings.json`.

## Local Services (Docker Compose)

```bash
cd testing/melli    && docker compose up -d   # Meilisearch :7700
cd testing/metrics  && docker compose up -d   # VictoriaMetrics :8428, Grafana :3000
cd testing/pocketid && docker compose up -d   # PocketID OIDC :1411
```

PocketID: run `testing/pocketid/register-app.sh` (creates the client and user), then `testing/pocketid/signin-token.sh` for a one-time access token. Its client ID/secret match `appsettings.Development.json`.

## Architecture

**Backend pipeline:** custom args → services (Sqids, data protection, OIDC, SQLite, Meilisearch, metrics, rate limiting) → `IRunBeforeAppStartup` hooks → middleware (health, security headers, exceptions, auth, rate limiting) → controllers at `/api/v1` → `wwwroot` static assets with SPA `index.html` fallback.

**Data:** EF Core + SQLite; NodaTime temporal types via a custom JSON converter; optimistic concurrency tokens. Auth is OpenID Connect against an external provider.

**Search:** SQLite is the source of truth; `Reciplex.Server.SearchExporter` syncs to Meilisearch using a lease renewer and breaker pattern. If Meilisearch is unreachable while `SearchExporter.Enable` is true, background services retry but searches fail. `Reciplex:SearchExporter:IndexPrefix` prefixes every index UID (used verbatim, so include any separator), letting multiple instances share one Meilisearch server. Use `--reset-search-export` instead of hand-editing `SearchExtractionTrackers` to force a full re-export; use `--reset-search-index` to drop the remote index first so stale documents can't survive the rebuild.

**Frontend:** Zustand for global state, TanStack Query for server state, React Hook Form for forms. All API calls go through XSRF middleware: fetch the token from `POST /api/v1/xsrf` (header `X-Requested-With: reciplex js`), then send it as `X-XSRF-TOKEN` on mutating requests. Routes live in `src/routes.tsx`; the PWA service worker excludes `/api` from caching.

## Code Style

- **C#:** CSharpier; analyzers at `AnalysisMode: Recommended`; `net11.0` with nullable + implicit usings (see `Directory.Build.props`).
- **TS/React:** Prettier + ESLint; TypeScript `strict`.
- **MUI:** no bare package-root imports (`@mui/material`) — use subpaths (`@mui/material/Button`).

## Testing

- Test assemblies are named `Tests.*` under `src/` and mirror the project they test.
- Tests live in the same namespace as the type under test, prefixed with `Tests.`, and mirror its folder structure.
- Name test methods `MethodName_StateUnderTest_ExpectedBehavior`.
- Each test covers one behavior with focused assertions and an easy-to-follow arrange/act/assert flow; split multi-behavior tests instead of adding `And` cases.

### When Editing

- Match the surrounding file: comment density, XML docs, naming, blank lines, and error handling. Don't add comments that restate the code; a file with no inline comments should stay that way.
- Keep diffs minimal. Don't reformat, reorder, or refactor unrelated code.
- Prefer patterns already present in the file or feature (e.g. `ExecuteUpdateAsync`, `Environment.Exit(-1)`, classes with `init` properties) over new abstractions, helpers, or interface members.
- Don't abuse records: use classes with `required`/`init` properties for DTOs, JSON/API responses, and entities. Reserve records for small immutable value objects or discriminated result types where value semantics are actually wanted.
- Don't add defensive branches for states the app can't reach; follow how neighbors resolve services and handle errors.
- Check formatting/build, then summarize in a few lines — no walkthrough of every edit.

## Known Issues & Gotchas

1. **Dev DB shows migrations as "Pending"** — `Dangerous_UseEnsureCreation: true` creates the schema without applying migrations, so `__EFMigrationsHistory` is missing.
2. **OIDC is required for most operations** — without a provider (or with `Oidc.Enable: false`), authenticated endpoints fail.
3. **Data protection** — production requires an encryption certificate (`Reciplex:DataProtection:EncryptionCertificate`/`EncryptionPrivateKey`) or startup throws. In dev, `InsecureDisableEncryption: true` disables encryption at rest and keys go to the default key ring; `KeyStorageDirectory` is the binding option (the committed `KeyDirectory` key does not bind).

## Container Deployment

```bash
podman build -t reciplex-server:$(git rev-parse --short HEAD) .
podman tag localhost/reciplex-server:$(git rev-parse --short HEAD) localhost/reciplex-server:latest

podman run -d --name reciplex -p 5000:5000 \
  -v ~/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro \
  -v reciplex-data:/var/opt/reciplex:Z \
  localhost/reciplex-server:latest \
  -R -C /etc/opt/reciplex/appsettings.json
```

The image exposes 8080/8443, runs as non-root (`$APP_UID`) on a chiseled base, expects read-only config at `/etc/opt/reciplex/appsettings.json`, and stores SQLite in `/var/opt/reciplex`. The example maps `5000:5000` because the deployment guide's config sets `"Urls": "http://0.0.0.0:5000"`; adjust the mapping to match your `Urls`.

See `docs/SETUP.debian-podman-caddy2-pocketid.md` for the full Debian + rootless Podman + Caddy + PocketID + systemd setup.
