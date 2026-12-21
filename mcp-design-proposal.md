# Reciplex MCP API — Suggested Plan

## Recommendation

Expose **workflow-shaped MCP tools** over the existing domain services, not thin wrappers around the HTTP controllers.

Key principles:

- Tools call `IRecipesService`, `IRecipeBooksService`, `IUsersService`, and `ISearchIndexFacade` directly — never loop back through HTTP.
- Hide HTTP plumbing: no `If-Match`, ETag syntax, Sqids internals, `after-id`/`before-id`, offsets, or split search `hits`/`books`/`recipes`.
- Return stable MCP-specific result shapes rather than controller DTOs.
- Reads of versioned resources return an opaque `version`; update/delete/share-link mutations require it. Partial updates merge under the supplied version so the model does not have to resend every field. Access-entry transitions hide concurrency behind a server-side read-modify-write retry loop.
- Account selection is ergonomic: tools accept an optional `account` argument. If omitted, it resolves automatically when the authenticated identity has exactly one account; zero or multiple accounts produce explicit errors.
- Use **progressive disclosure**: the default `tools/list` exposes only four small gateway tools (`search_tools`, `list_tools`, `get_tool`, `invoke_tool`). The full workflow catalog and its schemas stay out of the model’s context until a tool is discovered and used.
- Filter discovery by the caller’s granted scopes, and enforce the target tool’s scope again on every invocation.

This deliberately treats tool UX independently of the scoped HTTP API. In particular, it does not force an explicit account identifier on every call and does not make each tool mirror an existing controller/service method one-for-one.

---

## MCP basics used by this design

MCP is a JSON-RPC protocol. A server advertises a `tools` capability; clients discover tools with `tools/list` and invoke them with `tools/call`. Tool calls run over the authenticated Streamable HTTP endpoint (for example `/mcp`).

A tool definition in `tools/list` has:

| MCP field | Meaning here |
| --- | --- |
| `name` | Unique tool name, lowercase `snake_case` (valid MCP tool-name characters only) |
| `title` | Short human-readable label |
| `description` | One or two sentences about observable behavior and constraints — not a tutorial |
| `inputSchema` | JSON Schema 2020-12 object with `additionalProperties: false`; field descriptions carry constraints and defaults |
| `outputSchema` | JSON Schema 2020-12 for the result payload; every tool declares one |
| `annotations` | MCP hints: `title`, `readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint` |

All tools here have `openWorldHint: false`: they act only on Reciplex data. Read tools have `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`. Mutating tools default to non-destructive, non-idempotent unless listed otherwise in the tool reference. Annotations are only hints; the server always enforces authorization and validation.

Every `tools/call` uses the standard MCP result fields:

```json
{
  "content": [{ "type": "text", "text": "<compact JSON of structuredContent>" }],
  "structuredContent": { "...": "..." },
  "isError": false
}
```

- `structuredContent` is the authoritative result object and always conforms to the tool’s `outputSchema`.
- `content` contains one text block with the compact JSON of the same object, for clients that only consume text.
- Failures use the same shape with `isError: true` and an `ErrorEnvelope` in `structuredContent`.
- Each tool’s `outputSchema` is an `anyOf` of its success shape and the shared `ErrorEnvelope`.

**Protocol errors vs tool execution errors.** MCP distinguishes request-level protocol errors from tool execution failures:

- Authentication, malformed JSON-RPC, malformed `tools/call` params, and unknown directly-advertised MCP tool names use HTTP or standard JSON-RPC errors (for example `-32602` for an unknown tool in `direct` mode).
- Known tools report domain failures, invalid arguments, permissions problems, and gateway lookup failures as normal tool results with `isError: true` and a stable error code. This lets the model inspect the error and recover.

**v1 MCP surface.** Tools only: no resources, prompts, completions, elicitation, sampling, or task-augmented execution. Calls are synchronous; deletions return a queued status rather than a task handle. The advertised tool list is static for the lifetime of the connection (`listChanged: false`), and `tools/list` returns the whole surface in one page. In `gateway` mode that is four tools; in `direct` mode it is the scope-permitted workflow tools (24 when all scopes are granted).

Example: calling a workflow tool through the gateway:

```json
// tools/call request
{
  "name": "invoke_tool",
  "arguments": {
    "name": "update_recipe",
    "arguments": {
      "recipeKey": "r_8sK1",
      "version": "v_7a1c",
      "shortDescription": "Roasted tomato and basil soup"
    }
  }
}
```

A stale version returns a tool execution error (not a JSON-RPC error):

```json
{
  "content": [
    {
      "type": "text",
      "text": "{\"error\":{\"code\":\"version_conflict\",\"message\":\"The recipe was modified by another operation. Re-read it before retrying.\",\"details\":{\"resource\":\"recipe\",\"key\":\"r_8sK1\",\"currentVersion\":\"v_c92e\"}}}"
    }
  ],
  "structuredContent": {
    "error": {
      "code": "version_conflict",
      "message": "The recipe was modified by another operation. Re-read it before retrying.",
      "details": {
        "resource": "recipe",
        "key": "r_8sK1",
        "currentVersion": "v_c92e"
      }
    }
  },
  "isError": true
}
```

---

## Cross-cutting behavior

### Account context

Authentication identifies `(authority, subject)`; Reciplex resources belong to local accounts.

Every account-scoped workflow tool accepts an optional `account: string` argument. It is included in that tool’s `inputSchema` but omitted from the short signatures in the tool reference below. `list_my_accounts` and `create_account` are the only workflow tools without it.

- Explicit `account`: must belong to the authenticated identity. Missing or foreign accounts return `not_found` (never reveal another identity’s account).
- Omitted, one account: use it implicitly.
- Omitted, zero accounts: `account_required`, with `details.suggestedTool: "create_account"`.
- Omitted, multiple accounts: `account_ambiguous`, with `details.accounts` containing only the caller’s own `{ accountKey, displayName }` summaries.

### Versions and concurrency

- Resource-detail reads and list entries include `version` for accounts, books, and recipes; callers copy it verbatim into later mutations.
- Search results are references, not versioned records; call `get_recipe` or `get_book` before mutating.
- Account/book/recipe updates and deletes, and book share-link mutations, take the observed `version`.
- Partial recipe/book updates read the current record, check the supplied version, merge provided fields, then write with the same version. Concurrent writes are still rejected by the domain layer.
- Stale versions return `version_conflict`, with `details.currentVersion` when the caller can read the resource.
- Access-entry transitions (`approve_book_access`, `deny_book_access`, `revoke_book_access`, `withdraw_book_access`) do not take or return a version. The server re-reads the entry, applies the target state, and retries on internal concurrency contention; if the entry disappears during the race, the call returns `not_found`. `request_book_access` is idempotent and returns an existing entry unchanged.

### Pagination

- List and search tools take `limit` and optional opaque `cursor`, and return `Page<T>` with optional `nextCursor`. Omit `nextCursor` when there is no next page.
- Cursors encode internal pagination state and are bound to tool, account, filters, query, and limit. Reusing a cursor with different parameters or from another caller returns `validation_error`.
- No totals are promised because the services do not compute them. A page may be empty with no `nextCursor`.
- List tools default to `limit: 25` (range 1–100); `list_tools` defaults to 25 (range 1–50); `search_library` defaults to 10 (range 1–100); `search_tools` defaults to 5 (range 1–10). Sort order is deterministic and documented per tool.

### Mutation and creation behavior

- Partial updates reject calls that omit every mutable field.
- Create tools are not idempotent and accept no idempotency key in v1; clients must reconcile duplicates after ambiguous failures. `request_book_access` is the one idempotent mutating workflow.
- Deletions are immediate-hide, asynchronous-purge. Delete tools return the shared `DeletionQueuedResult` with `status: "deletion_queued"` and a warning that there is no MCP undo.
- Destructive tools rely on MCP `destructiveHint`, observed versions, and client confirmation. Only `delete_account` additionally requires `confirm: true` on the server.
- Field strings are not nullable; omit a field to leave it unchanged, or pass `""` where the field allows emptiness.
- Timestamps in results are ISO 8601 UTC strings. Keys, versions, and cursors are opaque strings.

### Errors

Tool failures use normal MCP tool results with `isError: true` and:

```json
{
  "error": {
    "code": "string",
    "message": "Concise, actionable sentence.",
    "details": {}
  }
}
```

| Code | Meaning |
| --- | --- |
| `validation_error` | Invalid/missing fields, unknown input field, bad cursor, missing confirmation |
| `not_found` | Missing or inaccessible resource/account/share target |
| `forbidden` | Visible resource, insufficient book permission |
| `insufficient_scope` | Caller lacks a required capability on an otherwise available call; hidden out-of-scope tools report `unknown_tool` instead |
| `account_required` / `account_ambiguous` | Account resolution needs explicit input |
| `version_conflict` | Stale version on an account/book/recipe or book share-link mutation |
| `search_unavailable` | Search disabled; suggest list tools |
| `unknown_tool` | `invoke_tool`/`get_tool` named no permitted catalog entry (nonexistent or out of scope); include close permitted suggestions |
| `rate_limited` / `internal_error` | Rate limit or unexpected failure reported as a tool error |

Stable `details` fields where applicable:

- `validation_error`: `{ "issues": [{ "path": "field.name", "message": "..." }] }` (or `{ "field": "...", "message": "..." }` for a single simple issue).
- `version_conflict`: `{ "resource": "account" | "book" | "recipe", "key": "...", "currentVersion": "..." }`; `currentVersion` is present when readable.
- `unknown_tool`: `{ "suggestions": ["name_1", "name_2"] }` (1–5 names when any are close).
- `account_required`: `{ "suggestedTool": "create_account" }`.
- `account_ambiguous`: `{ "accounts": [{ "accountKey": "...", "displayName": "..." }] }`.

Shared errors possible on tools: every tool can return `validation_error`, `rate_limited`, and `internal_error`; `insufficient_scope` applies only to a visible call missing another required capability. Account-scoped tools can also return `account_required`/`account_ambiguous`. Each tool entry lists its additional expected errors.

Errors must not leak whether an inaccessible book exists or expose other identities’ account details.

### Scopes and catalog filtering

Tools map to the existing OAuth scopes. A token must carry a tool’s required scope to discover and invoke it. Tools requiring an ungranted scope are treated as nonexistent: they are omitted from discovery and gateway lookups return `unknown_tool`, never revealing that the name exists.

| Scope | Tools |
| --- | --- |
| `users:read` | `list_my_accounts` |
| `users:write` | `create_account`, `update_account`, `delete_account` |
| `books:read` | `list_books`, `get_book`, `list_recipes`, `get_recipe`, `search_library` |
| `books:write` | `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`, `disable_book_share_link`, `create_recipe`, `update_recipe`, `delete_recipe`, `list_book_access`, `approve_book_access`, `deny_book_access`, `revoke_book_access` |
| `share-requests:read` | `check_book_access` |
| `share-requests:write` | `request_book_access`, `withdraw_book_access` |

- The gateway tools (`search_tools`, `list_tools`, `get_tool`, `invoke_tool`) require only an authenticated MCP session. Their metadata is filtered to tools the caller’s scopes permit; `invoke_tool` checks the target tool’s scope again.
- In `direct` mode, `tools/list` advertises only workflow tools the caller’s scopes permit. A direct `tools/call` to a non-advertised workflow name is an unknown MCP tool and uses the standard JSON-RPC unknown-tool protocol error.
- `search_tools` and `list_tools` omit out-of-scope tools entirely. `get_tool` and `invoke_tool` return `unknown_tool` for both nonexistent names and real names whose scope is missing, with suggestions drawn only from permitted tools — an unpermitted tool is indistinguishable from one that does not exist.
- Catalog results and `tools/list` remain static for the connection because the bearer token’s scopes do not change mid-session.

### Keeping descriptors useful without hand-holding

- Descriptions state what a tool does and its main constraint in one or two sentences. Detailed bounds, enums, defaults, and formats live in JSON Schema, not repeated prose.
- Discovery order is recommended, not enforced: callers that already know a tool name and arguments may call `invoke_tool` directly; `get_tool` is optional help.
- No tool requires a “setup” call beyond normal account resolution, and no tool description embeds multi-step orchestration scripts. Errors carry enough structure to recover.
- Lists return entry shapes; full recipe content (`details`) comes from `get_recipe`. Books use one shape for list and detail because they have no large detail field. Versioned resource mutations return the updated resource with its new version; access-entry mutations return the updated entry without exposing concurrency state.
- Clients remain responsible for human confirmation of destructive operations using MCP annotations; only account deletion enforces `confirm`.

---

## Progressive disclosure

The catalog has 24 workflow tools. Registering all of them directly would spend a large number of tokens on tool definitions during every session, even when the user only reads recipes. Keep the default context footprint tiny with a four-tool gateway; callers can enumerate all permitted tools with `list_tools` when they do not want to search.

### Always-advertised tool surface

In default `gateway` mode, only these four tools appear in `tools/list`:

| Tool | Inputs | Returns |
| --- | --- | --- |
| `search_tools` | `query?`, `category?` (`accounts`, `books`, `recipes`, `discovery`, `sharing`), `limit?` (1–10, default 5) | Category overview, or compact matches: `name`, `category`, one-line `summary`, `annotations` — **no schemas or full descriptions** |
| `list_tools` | `category?`, `limit?` (1–50, default 25), `cursor?` | Paginated compact summaries of all scope-permitted workflow tools: `name`, `category`, `summary`, `annotations` — **no schemas or full descriptions** |
| `get_tool` | `name` | One scope-permitted workflow tool’s full descriptor: description, `inputSchema`, `outputSchema`, annotations |
| `invoke_tool` | `name`, `arguments` | Same result/error envelope as directly invoking that workflow tool |

Discovery flow (recommended, not mandatory):

1. `search_tools` with no query/category returns only category names, summaries, and counts; or call `list_tools` to page through every permitted tool without searching.
2. `search_tools` with a query/category, or `list_tools`, returns matching tool names and one-line summaries.
3. `get_tool` loads the schema for the one tool the caller intends to use.
4. `invoke_tool` executes it.

Callers that already know a tool name can skip directly to `get_tool` or `invoke_tool`. Empty/omitted/whitespace-only `search_tools` filters must not dump the whole catalog; listing everything is an explicit `list_tools` choice. Matching is deterministic over tool name, category, summary, and keywords; no embeddings or external calls. Both discovery tools filter by the caller’s scopes as described above.

### Gateway semantics

- `search_tools`, `list_tools`, and `get_tool` are read-only and idempotent.
- `invoke_tool` is conservatively annotated `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`, because it can delegate to destructive tools. Matched tools still expose their own annotations through `search_tools`/`list_tools`/`get_tool`.
- `invoke_tool` resolves only scope-permitted names in the static workflow catalog, validates arguments against the same JSON schema, and calls the exact same handler, authorization, versioning, and error mapping as native exposure. It must not proxy arbitrary tools.
- Unknown names return `unknown_tool` with a few suggested names; a real catalog name requiring an ungranted scope is reported the same way, with suggestions drawn only from permitted tools; malformed arguments return `validation_error`.
- Discovery and invocation require the same authentication as any other MCP call. The catalog is metadata-only and filtered to scope-permitted tools; every invocation still enforces account, scope, and resource authorization.

### Exposure modes

Add a `Reciplex:Mcp:ToolExposure` option:

- `gateway` (default): `tools/list` advertises only the four gateway tools. Best for token-sensitive clients and local testing.
- `direct`: `tools/list` advertises the caller’s scope-permitted workflow tools natively with the same descriptors and handlers; gateway tools are not listed. Useful for clients that support large tool lists or for inspection.
- A hybrid mode that also exposes a few hot-path read tools can be added later if needed, but is not recommended initially. Revisit if conservative `invoke_tool` annotations cause excessive client confirmation prompts for reads.

Client-driven `tools/list_changed` category activation is a possible future enhancement, but the stateless gateway works consistently across MCP clients and should be the baseline.

### Catalog categories

| Category | Summary | Tools |
| --- | --- | --- |
| `accounts` | Inspect and manage your local accounts. | `list_my_accounts`, `create_account`, `update_account`, `delete_account` |
| `books` | Browse and manage recipe books and share links. | `list_books`, `get_book`, `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`, `disable_book_share_link` |
| `recipes` | Browse and manage recipes. | `list_recipes`, `get_recipe`, `create_recipe`, `update_recipe`, `delete_recipe` |
| `discovery` | Search accessible books and recipes. | `search_library` |
| `sharing` | Request and manage book access. | `check_book_access`, `request_book_access`, `withdraw_book_access`, `list_book_access`, `approve_book_access`, `deny_book_access`, `revoke_book_access` |

---

## Shared result shapes

The shapes below are shorthand for JSON objects and are published inside each tool’s `outputSchema`. Keys are camelCase.

```ts
interface Page<T> {
  items: T[];
  nextCursor?: string; // omitted when no next page
}

interface AccountSummary {
  accountKey: string;
  displayName: string;
  version: string;
}

interface Book {
  bookKey: string;
  name: string;
  shortDescription: string;
  owned: boolean;
  permissions: {
    mayView: boolean;
    mayEdit: boolean;
    mayDelete: boolean;
    mayShare: boolean;
    mayManageAccess: boolean;
  };
  sharing: {
    enabled: boolean;
    shareUrl?: string; // full invitation URL; present only when enabled and caller mayShare
  };
  version: string;
  created: string;
  lastModified: string;
}

interface RecipeSummary {
  recipeKey: string;
  name: string;
  shortDescription: string;
  bookKey: string;
  version: string;
}

interface RecipeView {
  recipeKey: string;
  bookKey: string;
  name: string;
  shortDescription: string;
  details: string;
  permissions: {
    mayView: boolean;
    mayEdit: boolean;
  };
  version: string;
  created: string;
  lastModified: string;
}

interface AccessEntry {
  collaboratorKey: string;
  displayName: string;
  status: "pending" | "approved" | "denied";
  mayEdit: boolean; // meaningful when approved
}

interface AccessStatusView {
  bookKey: string;
  name: string;
  shortDescription: string;
  status: "no_request" | "pending" | "approved";
  mayEdit?: boolean; // present when approved
}

type SearchResultItem =
  | {
      kind: "recipe";
      recipeKey: string;
      bookKey: string;
      name: string;
      shortDescription: string;
    }
  | {
      kind: "book";
      bookKey: string;
      name: string;
      shortDescription: string;
    };

interface DeletionQueuedResult {
  status: "deletion_queued";
  resource: "account" | "book" | "recipe";
  resourceKey: string;
  undoAvailable: false;
  warning: string; // "Hidden immediately; purge runs asynchronously. There is no MCP undo."
}

interface ToolAnnotations {
  title: string;
  readOnlyHint: boolean;
  destructiveHint: boolean;
  idempotentHint: boolean;
  openWorldHint: boolean;
}

interface ToolSummary {
  name: string;
  category: string;
  summary: string;
  annotations: ToolAnnotations;
}

interface ErrorEnvelope {
  error: {
    code: string;
    message: string;
    details?: Record<string, unknown>;
  };
}
```

Input bounds used throughout:

- `name`: non-empty string, max 128 chars (book/recipe); `displayName`: max 64 chars.
- `shortDescription`: string, 0–256 chars.
- `details`: string, 0–1,048,576 chars.
- `shareKey`: non-empty string (input to `check_book_access`/`request_book_access`).
- IDs, `version`, and `cursor` are opaque strings; do not parse or construct them. Access entries do not expose a version.
- All tool inputs reject unknown fields (`additionalProperties: false`).

---

## Tool reference

All IDs are opaque strings. All workflow tools in Books, Recipes, Discovery, and Sharing, plus `update_account`/`delete_account`, accept optional `account` as described in Account context. Unless noted otherwise, errors listed are in addition to the shared errors above.

### Gateway tools

#### `search_tools`

- **Description:** Find permitted Reciplex workflow tools by keyword or category. With no query or category, returns category summaries; otherwise returns compact tool matches without schemas.
- **Input:** `{ query?: string (≤200 chars), category?: "accounts" | "books" | "recipes" | "discovery" | "sharing", limit?: integer = 5 (1–10) }`
- **Returns:** one of:
  - Overview: `{ mode: "overview", categories: [{ name: string, summary: string, toolCount: integer }] }` — categories that contain at least one tool permitted by the caller’s scopes, no tool names.
  - Matches: `{ mode: "matches", matches: ToolSummary[], hasMore: boolean }` — `hasMore` is true when more permitted tools matched than were returned.
- **Rules:** Blank/whitespace-only `query` counts as omitted. With neither query nor category, return the overview; otherwise return matches only, never schemas or full descriptions. Filter to tools the caller’s scopes permit before counting, matching, and applying `limit`; category filter with no permitted tools returns empty matches. Deterministic ranking: exact name match, then name prefix/substring match, then keyword/summary matches; tie by name ascending. No pagination cursor.
- **Errors:** `validation_error` for invalid category/limit/query type.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `list_tools`

- **Description:** List all workflow tools permitted for the current caller without searching; returns compact summaries with pagination and no schemas.
- **Input:** `{ category?: "accounts" | "books" | "recipes" | "discovery" | "sharing", limit?: integer = 25 (1–50), cursor?: string }`
- **Returns:** `Page<ToolSummary>` — compact `name`, `category`, `summary`, `annotations`; no schemas or full descriptions.
- **Rules:** Filter to tools the caller’s scopes permit, apply optional category filter, then return in name ascending order. Cursor is bound to caller, category, and limit; invalid or foreign cursor returns `validation_error`. `nextCursor` omitted on the last page.
- **Errors:** `validation_error`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `get_tool`

- **Description:** Load a permitted workflow tool’s full descriptor, including input schema, output schema, and annotations.
- **Input:** `{ name: string }`
- **Returns:** `{ name, category, title, description, inputSchema: object, outputSchema: object, annotations: ToolAnnotations }`
- **Rules:** Looks up only the static workflow catalog; gateway tool names are not catalog entries. A real catalog tool whose required scope the caller lacks is indistinguishable from a nonexistent name and returns `unknown_tool` with `details.suggestions` of 1–5 permitted catalog names. Does not execute the tool.
- **Errors:** `unknown_tool`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `invoke_tool`

- **Description:** Invoke a workflow tool by name with arguments validated against its schema; returns that tool’s result or error unchanged.
- **Input:** `{ name: string, arguments: object }`
- **Returns:** the target workflow tool’s result unchanged — same `content`, `structuredContent`, and `isError`. Do not wrap the target result again.
- **Rules:** Resolves only scope-permitted static workflow catalog names (not gateway names). A real target lacking the required scope is treated as nonexistent and returns `unknown_tool` with suggestions from permitted tools. Validates `arguments` against the target’s exact `inputSchema`, including `account`; missing/invalid fields return the same `validation_error` shape as direct invocation. Runs the exact same handler, authorization, versioning, and error mapping as `direct` mode. Never proxies arbitrary tools.
- **Errors:** `unknown_tool`, `validation_error`, plus any error returned by the target (forwarded unchanged).
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

### Accounts

#### `list_my_accounts`

- **Description:** List local accounts belonging to the authenticated identity, with versions.
- **Input:** `{ limit?: integer = 25 (1–100), cursor?: string }` — no `account` argument.
- **Returns:** `Page<AccountSummary>`
- **Rules:** Returns only accounts mapped to the authenticated `(authority, subject)`. Stable creation order (oldest first). Returns an empty page when none exist; does not return `account_required`.
- **Errors:** none beyond shared.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `create_account`

- **Description:** Create a new local account for the authenticated identity.
- **Input:** `{ displayName: string (1–64 chars) }` — no `account` argument.
- **Returns:** `AccountSummary` (new account and initial version)
- **Rules:** The account is associated with the authenticated identity. No idempotency key; retrying after an ambiguous failure may create another account.
- **Errors:** `validation_error` for blank/oversized display name.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `update_account`

- **Description:** Update a local account’s display name under its observed version.
- **Input:** `{ version: string, displayName: string (1–64 chars) }` plus account context.
- **Returns:** `AccountSummary` with the new version.
- **Rules:** Resolves the account per Account context; explicit accounts not belonging to the caller return `not_found`. Requires the observed `version`.
- **Errors:** `not_found`, `version_conflict`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `delete_account`

- **Description:** Queue a local account and its owned content for deletion; requires explicit confirmation and version.
- **Input:** `{ version: string, confirm: true }` plus account context. `confirm` must be literal boolean `true`.
- **Returns:** `DeletionQueuedResult` with `resource: "account"` and `resourceKey` set to the resolved `accountKey`.
- **Rules:** Missing/false `confirm` returns `validation_error`. The account is hidden immediately; owned books/recipes and access entries are purged asynchronously. There is no MCP undo.
- **Errors:** `not_found`, `version_conflict`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

### Books

#### `list_books`

- **Description:** List recipe books you own or can access, with permissions and versions.
- **Input:** `{ limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<Book>`
- **Rules:** Includes books owned by the resolved account and books with approved access only. Stable creation order (oldest first). Uses the same `Book` shape as `get_book`; `sharing.shareUrl` is present only when sharing is enabled and the caller has `mayShare`.
- **Errors:** none beyond shared.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `get_book`

- **Description:** Read a recipe book’s details, permissions, sharing state, and version.
- **Input:** `{ bookKey: string }` plus account context.
- **Returns:** `Book`
- **Rules:** `sharing.shareUrl` is present only when sharing is enabled and the caller has `mayShare`; otherwise only `sharing.enabled` is returned. Missing or inaccessible books return `not_found` without revealing existence.
- **Errors:** `not_found`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `create_book`

- **Description:** Create a recipe book you own.
- **Input:** `{ name: string (1–128 chars), shortDescription: string (0–256 chars) }` plus account context.
- **Returns:** `Book` for the new book (owner permissions, sharing disabled, initial version).
- **Rules:** Both fields are required; `shortDescription` may be empty. The resolved account owns the new book.
- **Errors:** `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `update_book`

- **Description:** Partially update a recipe book under its observed version.
- **Input:** `{ bookKey: string, version: string, name?: string (1–128 chars), shortDescription?: string (0–256 chars) }` plus account context. At least one of `name` or `shortDescription` is required.
- **Returns:** `Book` with the new version.
- **Rules:** Verifies the supplied version, merges only supplied fields, and preserves omitted fields. Requires `mayEdit`. No fields supplied returns `validation_error`. Stale version returns `version_conflict` with the current version.
- **Errors:** `not_found`, `forbidden`, `version_conflict`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `delete_book`

- **Description:** Queue a recipe book for deletion under its observed version; immediate hide, no undo.
- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** `DeletionQueuedResult` with `resource: "book"` and `resourceKey` set to `bookKey`.
- **Rules:** Requires `mayDelete`. Book and its recipes disappear from reads, lists, and search immediately, then purge asynchronously. Share links and access entries stop being usable because the book is hidden. No server-side `confirm` field; relies on `destructiveHint`, version, and client confirmation.
- **Errors:** `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

#### `rotate_book_share_link`

- **Description:** Enable or rotate a book’s share key under its observed version; previous links stop working.
- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** `Book` with the new version and `sharing: { enabled: true, shareUrl: "https://<host>/books/<bookKey>/invitation/<shareKey>" }`.
- **Rules:** Requires `mayManageAccess` (owner-level access-management permission). If sharing was disabled, enables it; if enabled, replaces the key. Previous share URLs become invalid immediately, but existing collaborator access entries are unaffected. The full URL is built from the canonical configured `Reciplex:Mcp:PublicBaseUrl`, using `/books/{bookKey}/invitation/{shareKey}` with URL-encoded path segments; the raw share key is not a separate output field. Treat the URL as a bearer credential.
- **Errors:** `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

#### `disable_book_share_link`

- **Description:** Disable a book’s share link under its observed version; existing collaborators keep access.
- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** `Book` with the new version and `sharing: { enabled: false }` (no `shareUrl`).
- **Rules:** Requires `mayManageAccess`. Clears the share key; future access requests using old keys fail, while existing approved access entries remain valid. Existing pending requests remain reviewable.
- **Errors:** `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

### Recipes

#### `list_recipes`

- **Description:** List recipes across books you can access, or within one book.
- **Input:** `{ bookKey?: string, limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<RecipeSummary>`
- **Rules:** Without `bookKey`, returns recipes from all books the caller can view. With `bookKey`, restricts to that book and returns `not_found` if the book is missing or inaccessible. Stable creation order (oldest first). Recipes in deleted books or queued for deletion are excluded.
- **Errors:** `not_found` (when `bookKey` is supplied).
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `get_recipe`

- **Description:** Read a recipe’s full details, book key, permissions, and version.
- **Input:** `{ recipeKey: string }` plus account context.
- **Returns:** `RecipeView`
- **Rules:** Returns `not_found` when the recipe is missing, deleted, or its book is inaccessible. `permissions.mayEdit` indicates whether updates/deletion are permitted.
- **Errors:** `not_found`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `create_recipe`

- **Description:** Create a recipe in a book you can edit.
- **Input:** `{ bookKey: string, name: string (1–128 chars), shortDescription: string (0–256 chars), details: string (0–1,048,576 chars) }` plus account context.
- **Returns:** `RecipeView` for the new recipe (with `mayView: true`, `mayEdit: true`, initial version).
- **Rules:** All fields are required; descriptions/details may be empty. Book must be visible and editable; visible read-only book returns `forbidden`; missing/inaccessible book returns `not_found`. Details is stored as a markdown document.
- **Errors:** `not_found`, `forbidden`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `update_recipe`

- **Description:** Partially update a recipe under its observed version; omitted fields are preserved.
- **Input:** `{ recipeKey: string, version: string, name?: string (1–128 chars), shortDescription?: string (0–256 chars), details?: string (0–1,048,576 chars) }` plus account context. At least one mutable field is required.
- **Returns:** `RecipeView` with the new version.
- **Rules:** Verifies the supplied version, merges supplied fields, preserves all omitted fields, and writes once. Requires `mayEdit`; visible read-only recipe returns `forbidden`. No mutable fields supplied returns `validation_error`. Stale version returns `version_conflict` with the current version.
- **Errors:** `not_found`, `forbidden`, `version_conflict`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `delete_recipe`

- **Description:** Queue a recipe for deletion under its observed version; immediate hide, no undo.
- **Input:** `{ recipeKey: string, version: string }` plus account context.
- **Returns:** `DeletionQueuedResult` with `resource: "recipe"` and `resourceKey` set to `recipeKey`.
- **Rules:** Requires `mayEdit`. Recipe disappears from reads, lists, and search immediately, then purges asynchronously. No server-side `confirm` field; relies on `destructiveHint`, version, and client confirmation.
- **Errors:** `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

### Search and discovery

#### `search_library`

- **Description:** Search recipes and books by relevance, returning unified typed items and a next cursor.
- **Input:** `{ query: string (1–100 chars, non-blank), bookKeys?: string[] (1–100), kinds?: ("recipe" | "book")[] (1–2, unique), limit?: integer = 10 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<SearchResultItem>` — `items` in relevance order, each item tagged `kind` as `"recipe"` or `"book"`; `nextCursor` omitted when exhausted.
- **Rules:** Searches only books the caller can view. `bookKeys` limits results to those books and returns `not_found` if any supplied book is missing or inaccessible (do not reveal which). `kinds` defaults to both kinds. Disabled search returns `search_unavailable` with a message suggesting `list_recipes`/`list_books`. Empty results are a success with empty `items`. Cursor is bound to account, query, filters, kinds, and limit; changing them with the same cursor returns `validation_error`. Search items have no version; call `get_recipe`/`get_book` before mutating.
- **Errors:** `search_unavailable`, `not_found` (book filter), `validation_error`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

### Sharing and access requests

Owners cannot directly grant access to an arbitrary account. The workflow is share link → user request → owner review. The tools below only operate on an existing entry; they do not add a new collaborator by key. Status derivation: `Reviewed: false` = pending; `Reviewed: true` with view permission = approved; `Reviewed: true` without view permission = denied. `Reviewed` is one-way and never resets to false. Access-entry transitions hide concurrency from callers through a bounded read-modify-write retry loop.

#### `check_book_access`

- **Description:** Preview a shared book and check your access request status using its share key.
- **Input:** `{ bookKey: string, shareKey?: string }` plus account context.
- **Returns:** `AccessStatusView`
- **Rules:** Only for non-owners; an owner receives `validation_error` directing them to `get_book`. If an existing pending or approved entry exists for the caller, returns its status and `mayEdit` when approved (share key not required). With no entry, requires an active matching `shareKey`; otherwise returns `not_found`. A denied entry returns `not_found`. `status: "no_request"` means a valid share key matched but no request exists yet.
- **Errors:** `not_found`, `validation_error`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `request_book_access`

- **Description:** Request access to a shared book with its share key; repeated calls return the existing state.
- **Input:** `{ bookKey: string, shareKey: string (non-empty) }` plus account context.
- **Returns:** `AccessStatusView` with status `"pending"` or `"approved"`.
- **Rules:** Idempotent. Owner receives `validation_error`. Existing pending or approved entry returns its current state unchanged without creating another; concurrent duplicate requests resolve to the existing entry. Existing denied entry returns `not_found`, blocking resubmission. Otherwise requires an active matching share key; wrong/disabled/missing book or key returns `not_found` without revealing existence. Creates a pending entry (`Reviewed: false`).
- **Errors:** `not_found`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `withdraw_book_access`

- **Description:** Withdraw your pending request or relinquish approved access to a book.
- **Input:** `{ bookKey: string }` plus account context.
- **Returns:** `{ bookKey: string, withdrawn: true }`
- **Rules:** Requires an existing pending or approved entry. Removes the entry entirely and immediately; access is lost with no MCP undo. Owner receives `validation_error`. No entry, denied entry, or inaccessible/unknown book returns `not_found`. Concurrent changes are retried internally; if the entry disappears, returns `not_found`.
- **Errors:** `not_found`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

#### `list_book_access`

- **Description:** List collaborator access entries for a book you manage, with statuses and permissions.
- **Input:** `{ bookKey: string, status?: "pending" | "approved" | "denied", limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<AccessEntry>`
- **Rules:** Requires `mayManageAccess`; visible book without that permission returns `forbidden`; missing/inaccessible book returns `not_found`. Without `status`, returns all entries (the book owner is not listed as an entry). Optional status filters: pending (`Reviewed: false`), approved (`Reviewed: true` and `mayView`), denied (`Reviewed: true` and no view). Stable entry creation order. `mayEdit` is true only for approved edit access.
- **Errors:** `not_found`, `forbidden`, `validation_error`.
- **Annotations:** `readOnlyHint: true`, `destructiveHint: false`, `idempotentHint: true`, `openWorldHint: false`.

#### `approve_book_access`

- **Description:** Approve or update a collaborator’s book access as view or edit.
- **Input:** `{ bookKey: string, collaboratorKey: string, permission: "view" | "edit" }` plus account context.
- **Returns:** updated `AccessEntry`
- **Rules:** Requires `mayManageAccess`. `collaboratorKey` must identify an existing access entry for this book; owners/unknown users return `not_found`. Works on pending entries, re-approves denied entries, and changes permission on approved entries. Sets `Reviewed: true` (never back to false), grants view, and sets edit according to `permission`. Missing entry returns `not_found`. Concurrent changes retry internally; if the entry disappears, returns `not_found`.
- **Errors:** `not_found`, `forbidden`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`, `openWorldHint: false`.

#### `deny_book_access`

- **Description:** Deny a collaborator’s book access while retaining the entry to block resubmission.
- **Input:** `{ bookKey: string, collaboratorKey: string }` plus account context.
- **Returns:** updated `AccessEntry` with `status: "denied"` and `mayEdit: false`.
- **Rules:** Requires `mayManageAccess`. Existing entry required; owners/unknown users return `not_found`. Sets `Reviewed: true`, removes view/edit permissions, and keeps the row so `request_book_access` and `withdraw_book_access` treat it as unavailable. The owner may later re-approve or revoke it. Concurrent changes retry internally; if the entry disappears, returns `not_found`.
- **Errors:** `not_found`, `forbidden`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

#### `revoke_book_access`

- **Description:** Remove a collaborator’s access entry entirely.
- **Input:** `{ bookKey: string, collaboratorKey: string }` plus account context.
- **Returns:** `{ bookKey: string, collaboratorKey: string, status: "revoked" }`
- **Rules:** Requires `mayManageAccess`. Removes any existing entry (pending, approved, or denied) entirely and immediately; the user loses access with no undo. Once removed, the user may request again if an active share link is available. Missing entry returns `not_found`. Concurrent changes retry internally; if the entry disappears, returns `not_found`.
- **Errors:** `not_found`, `forbidden`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`, `openWorldHint: false`.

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
- `Reciplex.Server.Host` binds `Reciplex:Mcp` options (`Enabled`, `Audience`, `ToolExposure`, `PublicBaseUrl`), registers the gateway by default (or the scope-permitted catalog in `direct` mode), maps an authenticated Streamable HTTP endpoint (e.g. `/mcp`), and adapts the authenticated principal to an `McpCallerContext`.
- When MCP is enabled, validate `Reciplex:Mcp:PublicBaseUrl` at startup as an absolute `http`/`https` URL and use it to build full share URLs: `{PublicBaseUrl}/books/{bookKey}/invitation/{shareKey}` with URL-encoded path segments.
- Share scope/account authorization through a small shared abstraction rather than duplicating controller checks; enforce the scope mapping in both gateway resolution and direct invocation.
- Hide access-entry concurrency behind a domain transition method using a bounded read-modify-write retry loop over the entry’s concurrency tag; no entry version appears in MCP inputs or outputs.
- Keep `structuredContent` generation and `outputSchema` validation in one shared result serializer so success and error text blocks cannot drift from structured data.

Implementation phases:

1. Foundation: MCP package/project, options/DI/endpoint wiring, tool descriptor registry with required scopes, gateway tools (`search_tools`, `list_tools`, `get_tool`, `invoke_tool`), caller context, result/error conventions, cursor codec, fakes/test harness.
2. Read/discovery tools: accounts, books, recipes, unified search.
3. Book/recipe mutations: partial updates, version conflicts, validation, queued deletion behavior.
4. Sharing workflows plus internal access-entry transition retry loop and full share-URL construction.
5. Account mutations and destructive safeguards.
6. Host integration, end-to-end MCP client tests, docs and workflow examples, including the default gateway tool listing and token footprint.

Tests should cover the default `tools/list` exposing only the four gateway tools, scope filtering in gateway discovery and direct mode, out-of-scope names being indistinguishable from unknown names, catalog search/list pagination without schema payloads, `get_tool` schema loading, `invoke_tool` parity with direct mode (authorization, validation, errors, annotations), unknown-tool suggestions, the account-resolution matrix, all domain-result-to-error mappings, partial update/version races, access-entry contention retries with no caller-visible version, cursor validity and scoping, share URL construction and PublicBaseUrl validation, search edge cases, share-status derivation and one-way `Reviewed` behavior, destructive confirmations, `structuredContent`/text-block parity and `outputSchema` conformance, and an end-to-end create → update → conflict → search → share → approve → revoke workflow.

---

## Resolved decisions

1. **Account ergonomics:** Adopt the single-account implicit default; explicit `account` always accepted; zero accounts → `account_required`; multiple accounts → `account_ambiguous` listing only the caller’s accounts.
2. **Access-entry concurrency:** Keep it internal. Access-entry transitions use a bounded read-modify-write retry loop; callers never supply or receive an entry `version`. If an entry disappears during a race, return `not_found`.
3. **Destructive confirmation:** Require `confirm: true` only for `delete_account`; other destructive tools rely on observed versions, `destructiveHint`, and client confirmation.
4. **Owner-initiated invites:** Keep the share-key request/review flow only; no direct arbitrary-account grant tool.
5. **Terminology:** Use `book`/`books` and `account`; use resource-specific `accountKey`/`bookKey`/`recipeKey`, and `collaboratorKey` for sharing targets.
6. **Share link output:** Return a full share URL built from the canonical `Reciplex:Mcp:PublicBaseUrl` and the `/books/{bookKey}/invitation/{shareKey}` path; do not return a separate raw key field.
7. **Create idempotency:** Accept duplicate-create risk in v1; creates are non-idempotent and have no idempotency key. Reconcile ambiguous failures with list tools; revisit later if needed.
8. **Capability granularity:** Scope mapping is defined now using the existing OAuth scopes (`users:read`, `users:write`, `books:read`, `books:write`, `share-requests:read`, `share-requests:write`) and enforced on discovery and invocation.
9. **Catalog visibility:** Filter `search_tools`/`list_tools` metadata and `direct` `tools/list` by the caller’s scopes. Unpermitted tools are indistinguishable from nonexistent ones: `get_tool`/`invoke_tool` return `unknown_tool`, and direct-mode calls use the protocol unknown-tool error.
10. **Exposure mode:** Default to the four-tool `gateway` (`search_tools`, `list_tools`, `get_tool`, `invoke_tool`), with `direct` opt-in. `list_tools` gives callers a way to enumerate all permitted tools without keyword search while keeping schemas lazy-loaded through `get_tool`.
