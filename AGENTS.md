# Reciplex Development Guide

## Repository Structure

**Backend (.NET 11):**
- `src/Reciplex.Server.Host` — Main ASP.NET Core application; entry point at `Program.cs`
- `src/Reciplex.Server.Database` — EF Core + SQLite data layer with migrations
- `src/Reciplex.Server.Meilisearch` — Search index client (hand-rolled, not official Meilisearch SDK)
- `src/Reciplex.Server.SearchExporter` — Background services that sync SQLite → Meilisearch
- `src/Reciplex.Server.Abstractions` — Shared interfaces (`IRunBeforeAppStartup`, etc.)

**Frontend (React 19 + Vite 8):**
- `src/Reciplex.Client.Spa` — SPA with MUI 9, React Router 8, TanStack Query 5
- Uses Yarn 4 (package manager specified in `package.json`)
- Vite dev server proxies `/api` → `http://localhost:1993` (backend dev port)
- Build output goes to `dist/` (gitignored)

**Solution file:** `reciplex.sln` at repo root

## Build & Run Commands

### Backend
```bash
# Build the entire solution
dotnet build reciplex.sln

# Run the Host in development mode (port 1993)
dotnet run --project src/Reciplex.Server.Host

# The Host uses custom CLI args parsed in Program.cs:
#   -R  Clear all config sources (must come before -C/-c/-E)
#   -c <path>  Add optional JSON config file
#   -C <path>  Add mandatory JSON config file
#   -E  Enable environment variables with RCX_ prefix
#   --noArgs  Skip all custom arg parsing (use this for EF migrations)
```

### Frontend
```bash
cd src/Reciplex.Client.Spa

# Install dependencies (Yarn 4 required)
yarn install

# Development server (port 5173, proxies /api to backend)
yarn dev

# Production build
yarn build

# Preview production build
yarn preview
```

### Database Migrations
```bash
# IMPORTANT: Use -- --noArgs to pass through to the app and skip the custom parser
# The app's ParseAndApplyArgs method exits on unknown args like --applicationName

# List pending migrations
dotnet ef migrations list \
  --project src/Reciplex.Server.Database \
  --startup-project src/Reciplex.Server.Host \
  -- --noArgs

# Add a new migration
dotnet ef migrations add MigrationName \
  --project src/Reciplex.Server.Database \
  --startup-project src/Reciplex.Server.Host \
  -- --noArgs

# Apply migrations to database
dotnet ef database update \
  --project src/Reciplex.Server.Database \
  --startup-project src/Reciplex.Server.Host \
  -- --noArgs

# Remove last migration
dotnet ef migrations remove \
  --project src/Reciplex.Server.Database \
  --startup-project src/Reciplex.Server.Host \
  -- --noArgs
```

**Note:** The dev database uses `Dangerous_UseEnsureCreation: true` in `appsettings.Development.json`, which creates the schema without applying migrations. This means `migrations list` will show the initial migration as "Pending" even though the database works.

## Configuration

### Development Configuration
`src/Reciplex.Server.Host/appsettings.Development.json` is a checked-in default describing a fully local stack: PocketID OIDC at `http://localhost:1411` (see `testing/pocketid/`), SQLite at `./bin/recipe-book.db` (relative to the Host working directory), Meilisearch at `http://localhost:7700`, VictoriaMetrics at `http://localhost:8428`, and `DataProtection:InsecureDisableEncryption: true` (dev only — production requires an encryption certificate or the app throws at startup).

These committed values are defaults, not a requirement. OIDC/auth settings are routinely overridden machine-locally: the Host declares a `UserSecretsId`, so `dotnet user-secrets` overrides appsettings in Development; `-c`/`-C` JSON files and `-E` (env vars with `RCX_` prefix) also override. Don't assume the committed dev config reflects any particular environment, and never commit personal OIDC or secret overrides.

### Production Configuration
Users provide their own config file via `-C /path/to/config.json` or mount it into the container at `/etc/opt/reciplex/appsettings.json`.

## Testing Infrastructure

### Local Services (Docker Compose)
```bash
# Meilisearch (port 7700)
cd testing/melli && docker compose up -d

# VictoriaMetrics + Grafana (ports 8428, 3000)
cd testing/metrics && docker compose up -d

# PocketID (OIDC provider, port 1411)
cd testing/pocketid && docker compose up -d
```

### PocketID Setup
After starting PocketID:
1. Run `testing/pocketid/register-app.sh` to create the OIDC client and user
2. Run `testing/pocketid/signin-token.sh` to generate a one-time access token
3. The client ID and secret are hardcoded in `appsettings.Development.json`

## Frontend Architecture

### State Management
- **Zustand** for global state (see `src/Reciplex.Client.Spa/src/features/recipes/hooks/`)
- **TanStack Query** for server state and caching
- **React Hook Form** for form handling

### API Communication
- All API calls go through middleware pipeline that handles XSRF tokens
- XSRF token fetched from `/api/xsrf` endpoint (requires `X-Requested-With: reciplex js` header)
- Token sent via `X-XSRF-TOKEN` header on mutating requests

### Routing
- React Router 8 with lazy-loaded route components
- Routes defined in `src/Reciplex.Client.Spa/src/routes.tsx`
- PWA service worker configured to exclude `/api` routes from caching

## Backend Architecture

### Request Pipeline
1. Custom CLI args parsed in `Program.cs:ParseAndApplyArgs`
2. Kestrel configured (server header removed)
3. Services registered: short IDs (Sqids), data protection, OIDC, SQLite, Meilisearch, metrics, rate limiting
4. `IRunBeforeAppStartup` services run before app starts (e.g., SQLite WAL mode, migrations)
5. Middleware: health checks, security headers, exception handling, authentication, authorization, rate limiting
6. Controllers mapped at `/api/v1` prefix
7. Static assets served from `wwwroot` (frontend build output)
8. Fallback to `index.html` for SPA routing

### Database Layer
- **EF Core** with SQLite provider
- **NodaTime** for temporal types (converted to/from JSON via custom converter)
- **Concurrency tokens** for optimistic locking (random number generator provider)
- Domain services registered as singletons (see `WebApplicationBuilderExtensions.cs`)

### Authentication
- **OpenID Connect** via external identity provider
- Auth challenge initiated via `/api/challenge` endpoint
- User credentials extracted from OIDC claims and available via `HttpContext.OpenIdConnectCredentials()`

### Search Architecture
- **Source of truth:** SQLite database
- **Search index:** Meilisearch (external service)
- **Sync mechanism:** Background services in `Reciplex.Server.SearchExporter` export changes from SQLite to Meilisearch
- **Lease-based:** Uses lease renewer and breaker pattern for distributed coordination

## Code Style

### C# (.NET)
- **Formatter:** CSharpier (configured in `.config/dotnet-tools.json`)
- **Analyzers:** Enabled with `AnalysisMode: Recommended`
- **Target framework:** `net11.0`
- **Nullable:** Enabled
- **Implicit usings:** Enabled

### TypeScript/React
- **Formatter:** Prettier (configured in `.prettierrc.json`)
- **Linter:** ESLint with TypeScript and React plugins
- **Import restriction:** No direct `@mui/*` imports (must use subpaths like `@mui/material/Button`)
- **Strict mode:** Enabled in `tsconfig.app.json`

## Known Issues & Gotchas

1. **EF migrations commands fail without `-- --noArgs`:** The app's custom arg parser exits on unknown arguments like `--applicationName` that EF tools pass during design-time. Always append `-- --noArgs` to EF commands.

2. **Dev database shows migrations as "Pending":** The dev config uses `Dangerous_UseEnsureCreation: true` instead of applying migrations, so the `__EFMigrationsHistory` table doesn't exist and migrations appear pending.

3. **Frontend build requires Yarn 4:** The `packageManager` field specifies `yarn@4.15.0`. Use `corepack enable` to activate the correct version.

4. **OIDC required for most operations:** The app expects an external OIDC provider. Without one (or with `Oidc.Enable: false`), authenticated endpoints will fail.

5. **Search requires Meilisearch:** If `SearchExporter.Enable: true` but Meilisearch is unreachable, background services will retry but searches will fail.

6. **Data protection keys:** In production, provide an encryption certificate (`Reciplex:DataProtection:EncryptionCertificate`/`EncryptionPrivateKey`) or the app throws at startup. In development, `InsecureDisableEncryption: true` disables encryption at rest; keys land in the framework default key ring unless `KeyStorageDirectory` is configured. (Note: the committed dev config's `KeyDirectory` key does not bind — the option is named `KeyStorageDirectory`.)

## Container Deployment

### Building
```bash
# Build container image (multi-stage: Node builds SPA, .NET SDK builds backend)
podman build -t reciplex-server:$(git rev-parse --short HEAD) .

# Tag as latest for easier running
podman tag localhost/reciplex-server:$(git rev-parse --short HEAD) localhost/reciplex-server:latest
```

### Running
```bash
podman run -d \
  --name reciplex \
  -p 5000:5000 \
  -v ~/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro \
  -v reciplex-data:/var/opt/reciplex:Z \
  localhost/reciplex-server:latest \
  -R -C /etc/opt/reciplex/appsettings.json
```

The container:
- Exposes ports 8080 and 8443 internally (mapped to 5000 in the example above)
- Runs as non-root user (`$APP_UID`)
- Uses chiseled base image for minimal attack surface
- Expects config at `/etc/opt/reciplex/appsettings.json` (mounted read-only)
- Stores SQLite database in `/var/opt/reciplex` (persistent volume)

## Deployment Documentation

See `docs/SETUP.debian-podman-caddy2-pocketid.md` for a complete guide to deploying on Debian with:
- Rootless Podman containers
- Caddy reverse proxy with automatic TLS
- PocketID as the OIDC provider
- Systemd service configuration
