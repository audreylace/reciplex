# SECURITY.md — security review ledger (for AI agents)

This is the single source of truth for security reviews of this repository. Its purpose
is to make reviews **incremental**: read it before reviewing, update it after. Never
re-derive conclusions already recorded here; never re-report items in "Known & accepted"
unless the user explicitly asks for that area to be re-reviewed.

**Last review:** 2026-12-10 (baseline posture survey only — no formal review yet)
**Overall status:** unreviewed

## Protocol for agents (do this on every security-review request)

1. Read this file fully before touching code.
2. Determine what changed since the last review for each area in the attack-surface map:
   `git log --since="<last review date>" --oneline -- <paths>`. Areas with no relevant
   commits are already reviewed — say so, do not redo them.
3. Review only the diff plus any new areas. Verify that recorded baseline facts still
   hold where the diff touches them; if one no longer holds, update it here.
4. After reviewing, append a ledger entry (date, areas reviewed, findings, status:
   fixed / accepted / deferred) and update "Known & accepted". Entries are append-only;
   remove or rewrite one only with the user's explicit approval.
5. Report findings to the user in chat. Never commit a working exploit, never disclose
   publicly, never silently change security behavior without telling the user. Public
   reports go through the maintainer's GitHub (`audreylace/reciplex`), never via filed
   issues with exploit details.

## Attack-surface map (where security-relevant code lives)

Verified as of 2026-12-10. If a path moves, update this map.

| Area | Where | Notes |
| --- | --- | --- |
| AuthN/AuthZ wiring | `src/Reciplex.Server.Host/AccessControl/` | OIDC middleware, challenge handler, identity extraction |
| Identity claims | `AccessControl/HttpContextExtensions.cs` | `iss`+`sub` via `OpenIdConnectCredentials()`; all user data scoped to subject |
| Antiforgery (CSRF) | `Program.cs:AddAntiforgery` | `X-XSRF-TOKEN` header, cookie `Secure=Always`/`SameSite=Strict` |
| XSRF client flow | `src/Reciplex.Client.Spa/src/features/auth/` | token from `/api/xsrf` (needs `X-Requested-With: reciplex js`) |
| Data protection keys | `Program.cs:AddDataProtection` | throws at startup in prod without cert; `InsecureDisableEncryption` bypasses |
| Rate limiting | `Program.cs:ConfigureRateLimiting` | opt-in via `Reciplex:RateLimiting:Enable`; anon vs authenticated partitions |
| Response headers | `Program.cs:UseContentSecurityHeaders` | X-Frame-Options, nosniff, Referrer-Policy, Permissions-Policy only |
| Meilisearch auth | `src/Reciplex.Server.SearchExporter/WebApplicationBuilderExtensions.cs` | Bearer `SearchExporter:AuthenticationToken` |
| Secrets/config binding | `appsettings*.json`, `Options/`, `Program.cs:ParseAndApplyArgs` | `-c`/`-C` JSON, `-E` `RCX_` env vars, user-secrets |
| Container hardening | `Dockerfile` | chiseled, non-root user |
| Deployment/TLS | `docs/SETUP.debian-podman-caddy2-pocketid.md` | Caddy terminates TLS; app serves plain HTTP |

## Verified baseline facts (do not re-derive; verify still true when diff touches them)

- Auth is fully delegated to an external OIDC provider; no local user store or passwords.
- All API controllers are `[Authorize]` except `ChallengeController`, `XsrfController`
  (and health endpoints).
- No CSP header is emitted by the app. TLS/HSTS is the reverse proxy's job.
- SQLite recipe data is not encrypted at rest; filesystem permissions are the only protection.
- No CI workflows and no dependency scanning exist (`.github/workflows` absent).
- `appsettings.Development.json` contains throwaway credentials for the local `testing/`
  stack (PocketID, Meilisearch). They are not real secrets and must never be replaced
  with real ones in committed files.
- `Routing:InsecureTrustProxy`, `Oidc:InsecureDisableHttps`,
  `DataProtection:InsecureDisableEncryption` are local-dev-only flags.
- Key-storage option is `KeyStorageDirectory`; the dev config's `KeyDirectory` key does not bind.

## Known & accepted risks

Append entries as reviews confirm them. Status `proposed` means the agent observed it and
the user has not yet confirmed acceptance — ask, then flip to `accepted`.

| Date | Item | Status |
| --- | --- | --- |
| 2026-12-10 | No CSP header (personal project, reverse-proxy fronted) | proposed |
| 2026-12-10 | SQLite data not encrypted at rest | proposed |
| 2026-12-10 | No dependency scanning / CI | proposed |
| 2026-12-10 | Rate limiting opt-in, off by default | proposed |
| 2026-12-10 | Alpha quality, single maintainer, no SLA (see CONTRIBUTING.md) | proposed |

## Hard constraints (regression rules — never violate)

- Never commit a real secret (OIDC client secret, Meilisearch token, data-protection
  key, certificate) to source; secrets live in config files, user-secrets, or `RCX_` env vars.
- Never add `[AllowAnonymous]`, remove `[Authorize]`, or add local credential auth.
- Never disable antiforgery or relax its cookie policies.
- Never enable `Insecure*` flags in production-facing code, docs, or templates.
- Never log secrets, tokens, OIDC claims, or recipe content.
- Never claim data is encrypted at rest when it is not.
