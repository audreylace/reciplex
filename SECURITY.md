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

| Area                                              | Where                                                                   | Notes                                                                         |
| ------------------------------------------------- | ----------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| AuthN/AuthZ wiring                                | `src/Reciplex.Server.Host/AccessControl/`                               | OIDC middleware, challenge handler, identity extraction                       |
| Identity claims                                   | `AccessControl/HttpContextExtensions.cs`                                | `iss`+`sub` via `OpenIdConnectCredentials()`; all user data scoped to subject |
| Antiforgery (CSRF)                                | `Program.cs:AddAntiforgery`                                             | `X-XSRF-TOKEN` header, cookie `Secure=Always`/`SameSite=Strict`               |
| XSRF client flow                                  | `src/Reciplex.Client.Spa/src/features/auth/`                            | token from `/api/xsrf` (needs `X-Requested-With: reciplex js`)                |
| Data protection keys                              | `Program.cs:AddDataProtection`                                          | throws at startup in prod without cert; `InsecureDisableEncryption` bypasses  |
| Rate limiting                                     | `Program.cs:ConfigureRateLimiting`                                      | opt-in via `Reciplex:RateLimiting:Enable`; anon vs authenticated partitions   |
| Response headers                                  | `Program.cs:UseContentSecurityHeaders`                                  | X-Frame-Options, nosniff, Referrer-Policy, Permissions-Policy only            |
| Pipeline order, HSTS, proxy trust, error handling | `Program.cs:Main`, `UseProxySupport`, `UseRedirectOnError`              | detailed in "Security features added by Program.cs" below                     |
| Meilisearch auth                                  | `src/Reciplex.Server.SearchExporter/WebApplicationBuilderExtensions.cs` | Bearer `SearchExporter:AuthenticationToken`                                   |
| Secrets/config binding                            | `appsettings*.json`, `Options/`, `Program.cs:ParseAndApplyArgs`         | `-c`/`-C` JSON, `-E` `RCX_` env vars, user-secrets                            |
| Container hardening                               | `Dockerfile`                                                            | chiseled, non-root user                                                       |
| Deployment/TLS                                    | `docs/SETUP.debian-podman-caddy2-pocketid.md`                           | Caddy terminates TLS; app serves plain HTTP                                   |

## Security features added by `src/Reciplex.Server.Host/Program.cs`

Encoded from the source on 2026-12-10. If this file changes, update this section.

### Service registration (builder phase)

| Feature                      | Where                                 | Exact configuration                                                                                                                                                                                                                                      |
| ---------------------------- | ------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Server header removal        | `ConfigureKestrel`                    | `AddServerHeader = false` — no `Server` response header (runtime info leak blocked)                                                                                                                                                                      |
| Antiforgery (CSRF)           | `AddAntiforgery`                      | token header `X-XSRF-TOKEN`; cookie `SecurePolicy=Always`, `SameSite=Strict`                                                                                                                                                                             |
| Data protection keys         | `AddDataProtection`                   | optional `KeyStorageDirectory` → `PersistKeysToFileSystem`; `EncryptionCertificate`+`EncryptionPrivateKey` (PEM) → `ProtectKeysWithCertificate`; **throws `InvalidOperationException` at startup** if neither cert nor `InsecureDisableEncryption: true` |
| Authentication/authorization | `Main` + `builder.AddOpenIdConnect()` | `AddAuthentication()`/`AddAuthorization()`; OIDC handler from `AccessControl/AccessControlWebApplicationExtensions.cs`                                                                                                                                   |
| Rate limiting                | `ConfigureRateLimiting`               | three chained partitioned limiters (see below); all bypassed when `Reciplex:RateLimiting:Enable` is false                                                                                                                                                |
| Short IDs                    | `AddShortIds`                         | Sqids encoder for resource IDs (`MinLength`, `Alphabet`, `Banned` blocklist from `Reciplex:ShortIds`). Obfuscation only — access control is `[Authorize]` + subject scoping, never ID secrecy                                                            |
| Config sources               | `ParseAndApplyArgs`                   | `-R` clears all sources (must precede `-c`/`-C`/`-E` or the app exits `-1`); `-c` optional JSON; `-C` mandatory JSON; `-E` env vars with `RCX_` prefix; unknown args exit `-1`. This is the secrets injection path — never log parsed config             |
| Health checks                | `Main`                                | `/api/healthz` mapped **first** in the pipeline (anonymous, pre-auth); includes a DbContext check                                                                                                                                                        |

### Rate limiter partitions (`ConfigureRateLimiting`)

All three are chained via `PartitionedRateLimiter.CreateChained`; each checks
`OpenIdConnectCredentials()` and `Enable`, falling back to `GetNoLimiter` when limiting is
off. Rejection → `429` + `"Too many requests."` body. `QueueLimit = 0` everywhere (no queuing).

| Partition     | Applies to            | Algorithm                     | Key                          | Limits from                                                                                  |
| ------------- | --------------------- | ----------------------------- | ---------------------------- | -------------------------------------------------------------------------------------------- |
| authenticated | credentialed requests | sliding window                | `user_{Authority}_{Subject}` | `AuthUserMaxRequests` / `AuthUserWindowSeconds` / `AuthUserWindowSegments`                   |
| global anon   | anonymous requests    | token bucket (auto-replenish) | `global_anon`                | `GlobalBucketMaxTokens` / `GlobalBucketReplenishRate` / `GlobalBucketReplenishPeriodSeconds` |
| per-IP anon   | anonymous requests    | fixed window                  | `anon_ip_{RemoteIpAddress}`  | `PerIpMaxRequests` / `PerIpWindowSeconds`                                                    |

### Request pipeline order (`Main`)

```
/api/healthz → UseContentSecurityHeaders → UseRedirectOnError → UseAuthentication
→ UseHsts → UseProxySupport → UseAuthorization → UseRateLimiter
→ /api/v1 controllers → static assets → SPA fallback (index.html)
```

| Feature                         | Where                       | Notes                                                                                                                                                                                                                                                                                                                                     |
| ------------------------------- | --------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Response headers                | `UseContentSecurityHeaders` | appends `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy: geolocation=(), camera=(), microphone=()`. **No CSP.** Applied to every response, including error redirects                                                                                  |
| Error handling                  | `UseRedirectOnError`        | unhandled exceptions redirect to `/app-error`; no stack traces or exception details in responses                                                                                                                                                                                                                                          |
| HSTS                            | `app.UseHsts()`             | registered, but sits **before** `UseProxySupport` in the pipeline, so forwarded-header scheme rewriting happens after it — behind a plain-HTTP proxy the app never sees HTTPS and HSTS never fires. It only fires when the app itself terminates TLS. Don't claim "no HSTS support"; claim "HSTS is inert unless the app is HTTPS-facing" |
| HTTPS redirection / proxy trust | `UseProxySupport`           | `InsecureTrustProxy=false` → `UseHttpsRedirection()`. `InsecureTrustProxy=true` → `UseForwardedHeaders` with `KnownIPNetworks`/`KnownProxies` **cleared**, trusting `X-Forwarded-*` from any client (spoofable client IP/scheme — dev-only)                                                                                               |

## Production deployment topology (verified from `docs/SETUP.debian-podman-caddy2-pocketid.md`)

Encoded 2026-12-10. If the doc changes, re-verify this section.

- **Trust path:** internet → nftables NAT (80→8080, 443→8443, TCP + UDP/443 for HTTP/3) →
  Caddy (`Network=host`, `admin off`, automatic HTTPS) → Reciplex and PocketID, both
  published **loopback-only** (`127.0.0.1:5000`, `127.0.0.1:1411`). Caddy is the only
  externally reachable component; the app itself serves plain HTTP.
- **Isolation:** rootless Podman under a dedicated nologin user (uid 2001) with
  subuid/subgid ranges, systemd lingering, optional cgroup slice limits. Secrets live in
  the Podman secret store, mounted into containers at mode 0440; staging dir is `chmod 700`
  and deleted after import.
- **Documented prod config quirks — intentional, do not "fix" blindly:**
  - `Oidc:InsecureDisableHttps: true` is coupled to
    `BackChannelHostOverride: http://pocketid:1411`: the OIDC backchannel speaks plaintext
    HTTP over the internal Podman network. Dropping the flag without dropping the override
    breaks discovery; dropping the override without the flag is the safer end state.
  - `Routing:InsecureTrustProxy: true` is safe **only because** the app port is
    loopback-only. `UseProxySupport` clears `KnownProxies`/`KnownIPNetworks`, so any local
    process could spoof `X-Forwarded-For/Proto/Host` (defeats per-IP rate limiting and
    scheme trust). If publishing ever changes from `127.0.0.1:` to `0.0.0.0` or a public
    address, this becomes externally spoofable — treat that change as a security event.
  - `AllowedHosts: "*"` — the app does no Host validation; Caddy `server_name` routing is
    the only host filter.
- **The documented prod config enables neither `SearchExporter` nor `Metrics`** — the
  reference topology is Caddy + PocketID + Reciplex(SQLite) only. Don't assume
  Meilisearch/VictoriaMetrics exist in a deployment built from this doc.
  (`Reciplex:RateLimiting` was originally omitted from the doc's example config even
  though it is enabled in the real prod deployment — user-confirmed 2026-12-10; the doc
  example has since been corrected to include it.)
- **Auth cookie (from code, not doc):** `HttpOnly`, `SameSite=Strict`,
  `SecurePolicy=Always`, 14-day sliding expiration, `IsEssential`
  (`AccessControl/AccessControlWebApplicationExtensions.cs`). OIDC token lifetime is not
  used for session lifetime (`UseTokenLifetime=false`, `SaveTokens=false`).
- **Image supply chain:** Reciplex image is built from source and handed off as a tarball
  in `/var/lib/shared-container-tarballs` (root-owned, dir mode 755 — world-readable;
  image contains no secrets since they are runtime-mounted). Caddy and PocketID images use
  `AutoUpdate=registry`; Reciplex uses `AutoUpdate=local`.
- **Data-protection cert:** generated self-signed with `-days 365`; the doc documents no
  renewal path.

## Verified baseline facts (do not re-derive; verify still true when diff touches them)

- Auth is fully delegated to an external OIDC provider; no local user store or passwords.
- All API controllers are `[Authorize]` except `ChallengeController`, `XsrfController`
  (and health endpoints).
- No CSP header is emitted by the app. `UseHsts` is registered but inert behind a
  plain-HTTP proxy (see pipeline-order notes above); TLS termination is the reverse proxy's job.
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

Project status is not a risk factor: never justify accepting or downgrading a risk by
calling it a "personal project", "alpha", or "single maintainer". Risks are accepted on
technical merit only.

| Date       | Item                                                                                                                                                                  | Status                                                  |
| ---------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------- |
| 2026-12-10 | No CSP `script-src` policy — a strict script policy breaks the React SPA; this is a known limitation, not an oversight (user-confirmed)                               | accepted                                                |
| 2026-12-10 | SQLite data not encrypted at rest                                                                                                                                     | accepted                                                |
| 2026-12-10 | No dependency scanning / CI                                                                                                                                           | accepted                                                |
| 2026-12-10 | Rate limiting: enabled in prod (user-confirmed — is enabled, or will be after next deploy). The doc example config omitted `Reciplex:RateLimiting`; doc corrected 2026-12-10 | accepted |
| 2026-12-10 | OIDC backchannel is plaintext HTTP inside the Podman network (`InsecureDisableHttps` + `BackChannelHostOverride`)                                                     | accepted                                                |
| 2026-12-10 | `InsecureTrustProxy: true` in documented prod config — safe only while app ports stay loopback-bound; any public re-publish makes `X-Forwarded-*` spoofable           | accepted                                                |
| 2026-12-10 | Documented nftables ruleset defines filter chains but adds no filter rules (NAT only) — host isolation rests on rootless Podman loopback publishing, not the firewall | accepted                                                |
| 2026-12-10 | Data-protection cert generated with `-days 365`, no documented renewal path — expiry breaks key protection                                                            | accepted                                                |
| 2026-12-10 | `AllowedHosts: "*"` — no Host-header validation in the app; Caddy `server_name` is the only host filter                                                               | accepted                                                |

## Hard constraints (regression rules — never violate)

- Never commit a real secret (OIDC client secret, Meilisearch token, data-protection
  key, certificate) to source; secrets live in config files, user-secrets, or `RCX_` env vars.
- Never add `[AllowAnonymous]`, remove `[Authorize]`, or add local credential auth.
- Never disable antiforgery or relax its cookie policies.
- Never enable `Insecure*` flags in production-facing code, docs, or templates.
- Never log secrets, tokens, OIDC claims, or recipe content.
- Never claim data is encrypted at rest when it is not.
