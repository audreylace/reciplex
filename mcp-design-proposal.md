# Reciplex MCP API — Suggested Plan

## Recommendation

Expose **workflow-shaped MCP tools** over the existing domain services, not thin wrappers around the HTTP controllers.

Key principles:

- Tools call `IRecipesService`, `IRecipeBooksService`, `IUsersService`, and `ISearchIndexFacade` directly — never loop back through HTTP.
- Hide HTTP plumbing: no `If-Match`, ETag syntax, Sqids internals, `after-id`/`before-id`, offsets, or split search `hits`/`books`/`recipes`.
- Return stable MCP-specific result shapes rather than controller DTOs.
- Reads return an opaque `version`; mutations require it. Partial updates merge under the supplied version so the model does not have to resend every field.
- Account selection is ergonomic: tools accept an optional `account` argument. If omitted, it resolves automatically when the authenticated identity has exactly one account; zero or multiple accounts produce explicit errors.
- Use **progressive disclosure**: the default `tools/list` exposes only three small gateway tools (`search_tools`, `get_tool`, `invoke_tool`). The full workflow catalog and its schemas stay out of the model’s context until a tool is discovered and used.

This deliberately treats tool UX independently of the scoped HTTP API. In particular, it does not force an explicit `userKey` on every call and does not make each tool mirror an existing controller/service method one-for-one.

---

## Cross-cutting behavior

### Account context

Authentication identifies `(authority, subject)`; Reciplex resources belong to local accounts.

- Explicit `account`: must belong to the authenticated identity.
- Omitted, one account: use it implicitly.
- Omitted, zero accounts: `account_required`, directing the caller to `create_account`.
- Omitted, multiple accounts: `account_ambiguous`, returning only the caller’s own account summaries.

### Versions and concurrency

- Every readable resource includes `version`.
- Every update/delete/share-management mutation takes the observed `version`.
- Partial recipe/book updates read the current record, check the supplied version, merge provided fields, then write with the same version. The service still protects against concurrent writes.
- Stale versions return `version_conflict`, with the current version when readable.
- Deletions are immediate-hide, asynchronous-purge. Tools report `deletion_queued` and warn there is no MCP undo.
- Collaborator access operations need a small domain extension to expose and check the existing access-entry `ConcurrencyTag`.

### Pagination

- Lists and search take `limit` and optional opaque `cursor`, returning `nextCursor`.
- Cursors encode internal pagination state and are tied to tool/account/filter/query; invalid or foreign cursors return `validation_error`.
- No totals are promised because the services do not compute them.

### Errors

Tool failures use normal MCP tool results with `isError: true` and a stable structured error:

| Code | Meaning |
| --- | --- |
| `validation_error` | Invalid/missing fields, bad cursor, missing confirmation |
| `not_found` | Missing or inaccessible resource/account/share target |
| `forbidden` | Visible resource, insufficient book permission |
| `insufficient_scope` | Caller lacks the required tool capability |
| `account_required` / `account_ambiguous` | Account resolution needs explicit input |
| `version_conflict` | Stale version or entry version |
| `search_unavailable` | Search disabled; suggest list tools |
| `unknown_tool` | `invoke_tool`/`get_tool` named no catalog entry; include close suggestions |
| `rate_limited` / `internal_error` | Transport/rate-limit/unexpected failure |

Errors must not leak whether an inaccessible book exists or expose other identities’ account details.

---

## Progressive disclosure

The catalog has roughly two dozen workflow tools. Registering all of them directly would spend a large number of tokens on tool definitions during every session, even when the user only reads recipes. Keep the default context footprint tiny with a three-tool gateway.

### Always-advertised tool surface

Only these three tools appear in the default `tools/list`:

| Tool | Inputs | Returns |
| --- | --- | --- |
| `search_tools` | `query?`, `category?` (`accounts`, `books`, `recipes`, `discovery`, `sharing`), `limit?` (1–10, default 5) | Compact matches: `name`, `category`, one-line summary, annotations — **no schemas or full descriptions** |
| `get_tool` | `name` | One tool’s full description, `inputSchema`, result shape, and annotations |
| `invoke_tool` | `name`, `arguments` | Same result/error envelope as directly invoking that workflow tool |

Discovery flow:

1. `search_tools` with no query returns only category names, summaries, and counts.
2. `search_tools` with a query/category returns matching tool names and one-line summaries.
3. `get_tool` loads the schema for the one tool the caller intends to use.
4. `invoke_tool` executes it.

Callers that already know a tool name can skip directly to `get_tool` or `invoke_tool`. Empty/omitted search filters must not dump the whole catalog. Matching is deterministic over tool name, category, summary, and keywords; no embeddings or external calls.

### Gateway semantics

- `search_tools` and `get_tool` are read-only and idempotent.
- `invoke_tool` is conservatively annotated `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`, because it can delegate to destructive tools. Matched tools still expose their own annotations through `search_tools`/`get_tool`.
- `invoke_tool` resolves only names in the static catalog, validates arguments against the same JSON schema, and calls the exact same handler, authorization, versioning, and error mapping as native exposure. It must not proxy arbitrary tools.
- Unknown names return `unknown_tool` with a few suggested names; malformed arguments return `validation_error`.
- Discovery and invocation require the same authentication as any other MCP call. The catalog is metadata-only; every invocation still enforces account and resource authorization, returning `insufficient_scope` when needed.

### Exposure modes

Add a `Reciplex:Mcp:ToolExposure` option:

- `gateway` (default): advertise only the three gateway tools. Best for token-sensitive clients and local testing.
- `direct`: advertise the full workflow catalog natively with the same descriptors and handlers. Useful for clients that support large tool lists or for inspection.
- A hybrid mode that also exposes a few hot-path read tools can be added later if needed, but is not recommended initially.

Client-driven `tools/list_changed` category activation is a possible future enhancement, but the stateless gateway works consistently across MCP clients and should be the baseline.

### Catalog categories

| Category | Tools |
| --- | --- |
| `accounts` | `list_my_accounts`, `create_account`, `update_account`, `delete_account` |
| `books` | `list_books`, `get_book`, `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`, `disable_book_share_link` |
| `recipes` | `list_recipes`, `get_recipe`, `create_recipe`, `update_recipe`, `delete_recipe` |
| `discovery` | `search_library` |
| `sharing` | `check_book_access`, `request_book_access`, `withdraw_book_access`, `list_book_access`, `approve_book_access`, `deny_book_access`, `revoke_book_access` |

---

## Proposed tool catalog

All IDs are opaque strings. `account` is optional on account-scoped tools and follows the resolution rules above. These entries are the workflow catalog: in default `gateway` mode they are discovered through `search_tools`/`get_tool` and invoked through `invoke_tool`; in `direct` mode they are advertised natively. Both modes use the same handlers.

### Accounts

| Tool | Purpose |
| --- | --- |
| `list_my_accounts` | List the authenticated identity’s local accounts and versions |
| `create_account` | Create a local account for the authenticated identity |
| `update_account` | Update display name with version |
| `delete_account` | Queue account deletion; requires `confirm: true` and version |

### Cookbooks

| Tool | Purpose |
| --- | --- |
| `list_books` | Browse owned and approved shared books with permissions and version |
| `get_book` | Read book details, permissions, sharing state; expose share key only when caller may share |
| `create_book` | Create a book |
| `update_book` | Partial update under version |
| `delete_book` | Queue deletion under version; destructive |
| `rotate_book_share_link` | Enable/rotate share key under version; invalidates previous links |
| `disable_book_share_link` | Clear share key under version; existing collaborators retain access |

### Recipes

| Tool | Purpose |
| --- | --- |
| `list_recipes` | Browse recipes across accessible books or one book |
| `get_recipe` | Read full recipe details, book key, permissions, and version |
| `create_recipe` | Add a recipe to a book |
| `update_recipe` | Partial update under version; preserves unspecified fields |
| `delete_recipe` | Queue deletion under version; destructive |

### Search / discovery

| Tool | Purpose |
| --- | --- |
| `search_library` | Search books and recipes by relevance, returning unified typed results plus `nextCursor` |

This hides the raw search response: hits are resolved into ordered `recipe`/`book` items, kind filtering and book filters are supported, and disabled search maps to `search_unavailable`.

### Sharing and access requests

| Tool | Purpose |
| --- | --- |
| `check_book_access` | Preview a shared book and access status using a share key |
| `request_book_access` | Request access via share key; idempotent |
| `withdraw_book_access` | Withdraw own request or relinquish approved access; destructive |
| `list_book_access` | List pending/approved/denied collaborator entries with versions |
| `approve_book_access` | Approve an existing request as view or edit, under entry version |
| `deny_book_access` | Deny an existing request, retaining the row so resubmission is blocked |
| `revoke_book_access` | Remove an existing access entry entirely, under entry version |

Important domain constraint reflected in the tools: owners cannot directly grant access to an arbitrary account. The workflow is share link → request → owner review. (`UpdateUsersShareAccessAsync` intentionally rejects adding new entries.)

Representative behavior:

```json
// update_recipe input
{
  "recipeKey": "r_8sK1",
  "version": "v_7a1c",
  "shortDescription": "Roasted tomato and basil soup"
}

// stale version result
{
  "error": {
    "code": "version_conflict",
    "message": "The recipe was modified by another operation. Re-read it before retrying.",
    "details": {
      "resource": "recipe",
      "key": "r_8sK1",
      "currentVersion": "v_c92e"
    }
  }
}
```

MCP annotations:

- Read tools: `readOnlyHint: true`, `idempotentHint: true`, `openWorldHint: false`.
- Create/update tools: non-destructive, non-idempotent.
- Delete/deny/revoke/share-link changes: `destructiveHint: true`.
- `request_book_access`: idempotent.

---

## What not to expose

- 1:1 HTTP wrappers such as `patch_shared_access`, raw search responses, or `put_recipe`.
- Auth/session plumbing: login, sign-out, XSRF, challenge endpoints.
- Maintenance operations: migrations, search export resets, index drops, deletion workers, health/metrics.
- Cross-identity user lookup or any global user directory.
- A direct “grant this arbitrary account access” tool without domain support.
- Raw IDs, ETags, offsets, cursors, or encode/decode tools.
- God tools with large action switches or silent bulk mutation.
- MCP resources/prompts in v1; start with tools only and revisit later.

---

## Architecture and implementation shape

Recommended layering:

- New `src/Reciplex.Server.Mcp` library containing tool classes, a tool descriptor/catalog registry (name, category, summary, keywords, schemas, annotations, handler), the gateway tools, MCP DTOs, error mapping, account resolution, cursor codec, partial-merge helpers, and unified search mapping.
- Tool classes inject domain services only — not `ApplicationDbContext` and not controllers.
- `Reciplex.Server.Host` binds `Reciplex:Mcp` options (`Enabled`, `Audience`, `ToolExposure`), registers the gateway by default (or the full catalog in `direct` mode), maps an authenticated Streamable HTTP endpoint (e.g. `/mcp`), and adapts the authenticated principal to an `McpCallerContext`.
- Share scope/account authorization through a small shared abstraction rather than duplicating controller checks.
- Expose access-entry concurrency tags via the domain service so approve/deny/revoke are version-safe.

Implementation phases:

1. Foundation: MCP package/project, options/DI/endpoint wiring, tool descriptor registry, gateway tools (`search_tools`, `get_tool`, `invoke_tool`), caller context, result/error conventions, cursor codec, fakes/test harness.
2. Read/discovery tools: accounts, books, recipes, unified search.
3. Book/recipe mutations: partial updates, version conflicts, validation, queued deletion behavior.
4. Sharing workflows plus access-entry version support.
5. Account mutations and destructive safeguards.
6. Host integration, end-to-end MCP client tests, docs and workflow examples, including the default gateway tool listing and token footprint.

Tests should cover the default `tools/list` exposing only the gateway tools, catalog search ranking/filtering without schema payloads, `get_tool` schema loading, `invoke_tool` parity with direct mode (authorization, validation, errors, annotations), unknown-tool suggestions, the account-resolution matrix, all domain-result-to-error mappings, partial update/version races, cursor validity and scoping, search edge cases, share-status derivation and one-way `Reviewed` behavior, destructive confirmations, and an end-to-end create → update → conflict → search → share → approve → revoke workflow.

---

## Open decisions for your review

1. **Account ergonomics:** Adopt single-account implicit default + `account_ambiguous` error? Recommended, though it intentionally diverges from the security proposal’s explicit-`userKey` rule.
2. **Access-entry versions:** Add the small DAO/service extension so approve/deny/revoke are version-safe? Recommended.
3. **Destructive confirmation:** Require explicit `confirm: true` only for account deletion, relying on version + `destructiveHint` for other destructive tools? Recommended for v1.
4. **Owner-initiated invites:** Keep the share-key request/review flow only, or add direct grants as a domain feature? Recommended: keep current flow.
5. **Terminology:** Use `book`/`books` and `account` versus “cookbook” and `userKey`; choose whether returned fields use `key` or resource-specific names like `bookKey`.
6. **Share link output:** Return only `shareKey`, or construct a full URL from configured public base URL? Recommended: return the key unless a canonical public URL is configured.
7. **Create idempotency:** Accept duplicate-create risk on ambiguous retries, or add idempotency keys later? Recommended: phase 2.
8. **Capability granularity:** Keep tool design independent of final scopes, then map read/write/account/share capabilities during security integration.
9. **Catalog visibility:** Make all catalog entries discoverable through `search_tools` regardless of scope and return `insufficient_scope` on invocation, rather than filtering discovery by scope? Recommended.
10. **Exposure mode:** Default to the three-tool `gateway` with `direct` as an opt-in, or expose a small hybrid set of hot-path read tools directly? Recommended: `gateway` default only, to minimize context tokens.
