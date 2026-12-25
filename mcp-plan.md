# Reciplex MCP API — Consolidated Implementation Plan

This is the single authoritative plan for the Reciplex MCP server.

The official MCP C# SDK is in use and the core gateway has been implemented in
`src/Reciplex.Server.Mcp`. Sections 1–2 describe what exists today and the boundary to keep.
Sections 3–4 are the product contract. Sections 5–7 are the remaining implementation plan.

---

## 1. Implemented core

Packages (`Directory.Packages.props`): `ModelContextProtocol` 2.5.0 and
`ModelContextProtocol.AspNetCore` 2.5.0.

Implemented in `src/Reciplex.Server.Mcp`:

| Area | Files / behavior |
| --- | --- |
| Endpoint | `MapReciplexMcp()` maps the stateless SDK endpoint at `/api/v1/mcp`, requires JWT bearer authentication, and rejects cross-origin browser requests via the same-origin check. |
| Registration | `AddReciplexMcp()` configures the stateless SDK server, `listChanged: false`, gateway-only per-request `ToolCollection`, SDK authorization filters, and the call-tool error filter. |
| Authorization | `[RequireMcpScope]` implements `IAuthorizationRequirementData`; `McpScopeRequirement` + `McpScopeAuthorizationHandler` authorize against normalized scope claims via `ScopeClaims` in `Reciplex.Server.AccessControl`. All declared scopes are required. |
| Catalog | `McpToolCatalog` builds an immutable, name-sorted catalog from SDK `McpServerTool` instances, validates workflow tools (`McpToolValidator`), keeps gateway tools separate, and is the single visibility authority (`GetVisibleToolsAsync`, `RequireVisibleAsync`). |
| Metadata | `[McpToolCategory]` carries only the five known categories; `[McpGatewayTool]` separates gateway tools from workflow tools. Discovery summaries use the SDK `Description` with no custom summary/keywords metadata. |
| Errors | `McpToolException` carries stable error codes/details; `McpToolResultMapper` maps failures to `CallToolResult` with `isError: true`, `structuredContent = { error: ... }`, and one compact JSON text block; `McpToolErrorFilter` applies it at the SDK call boundary. `McpProtocolException`/`InputRequiredException` and cancellation pass through. |
| Gateway tools | `ListToolsTool`, `GetToolTool`, `InvokeToolTool` in `Gateway/`, with SDK-generated schemas, annotations, typed DTO responses, and shared `McpArgumentValidator` checks. `invoke_tool` resolves through the catalog so out-of-scope is indistinguishable from unknown, forwards the target result unchanged, and runs the target with the same user/services/request context. |
| Workflow tools | One `[McpServerToolType]` class per tool in `Accounts/`: `ListMyAccountsTool` (`list_my_accounts`, `users:read`), `CreateAccountTool` (`create_account`), `UpdateAccountTool` (`update_account`), and `DeleteAccountTool` (`delete_account`). Account mutations reuse `CreateUserArgsValidator`/`UpdateUserArgsValidator` (made public where rules align) plus MCP FluentValidation validators for tool-only fields (`AccountVersionValidator`, display-name match), use `McpAccountResolver`, require `users:read`, `users:write`, and observed versions; create/update return `AccountSummary` and delete returns plain success. `delete_account` requires the resolved account's current display name. |
| Tests | `Tests.Reciplex.Server.Mcp`: HTTP/protocol behavior, auth/origin checks, scope authorization, catalog validation, gateway discovery, `list_tools` pagination, invocation pass-through, error mapping, cancellation, and `list_my_accounts`. |

### Core gaps to close next

These are deliberate remaining gaps in the current core, not reasons to replace it:

1. **`search_tools` is not implemented.** The gateway currently advertises three tools
   (`get_tool`, `invoke_tool`, `list_tools`), and tests assert three. Add `search_tools`
   so the default gateway surface is the specified four tools.
2. **No `Reciplex:Mcp` options binding.** `AddReciplexMcp()` takes no configuration and
   always exposes gateway mode. `Enabled`, `Audience`, `ToolExposure`, and `PublicBaseUrl`
   (including startup validation) are not wired.
3. **No `direct` exposure mode.** `ConfigureSessionOptions` always installs gateway tools.
   Direct mode must install the caller's scope-visible workflow tools instead.
4. **Validation error details are generic for binder failures.** `McpToolResultMapper`
   maps `JsonException`/binding `ArgumentException` to `{ field: "arguments" }`. Direct
   binding still relies on the SDK; add stable issue details for domain validation and
   confirm unknown-field rejection through `[JsonUnmappedMemberHandling(Disallow)]`.
5. **Some workflow helpers remain.** Account resolution (`McpAccountResolver`), account
   conflict mapping (`AccountConflictMapper`, using `ConflictResult.CurrentConcurrencyTag`
   before any fallback read), and error factories are implemented.
   Partial-update, book/recipe, share URL, access-status, and search mapping helpers remain
   to be added with the workflow tools that need them. OIDC identity extraction lives in
   `Reciplex.Server.AccessControl` as `ClaimsPrincipal` extension methods.
6. **Host wiring has no enable gate.** `Reciplex.Server.Host` always calls
   `AddReciplexMcp()`/`MapReciplexMcp()`. Bind options and honor `Enabled` once options are
   added; existing global rate limiting/middleware stays in front of the endpoint.

Decisions reflected in the current code: discovery metadata uses standard SDK fields
(`title`, `description`) plus the `[McpToolCategory]` category only; there is no custom
summary/keywords metadata.

---

## 2. Architecture and ownership

Use the SDK for protocol and tool mechanics; keep only the policy hooks the SDK does not
model.

| Concern | Owner |
| --- | --- |
| JSON-RPC envelope, protocol version, 2026-07-28 stateless metadata/headers | SDK |
| Streamable HTTP transport, content negotiation, cancellation | SDK |
| `server/discover`, `tools/list`, `tools/call`, protocol error codes | SDK |
| Tool registration, input/output schema generation, argument binding, JSON conversion | SDK |
| `content` text block + `structuredContent`, `CallToolResult`/`IsError` on success | SDK |
| DI scopes, `ClaimsPrincipal` injection, request cancellation | SDK |
| Catalog category | Reciplex `[McpToolCategory]` attribute (category only; summary/description use SDK fields) |
| OIDC identity (`iss`/`sub`) extraction | `Reciplex.Server.AccessControl` `ClaimsPrincipal` extension methods |
| Declarative per-tool scope authorization (`[RequireMcpScope]`) | Reciplex attribute + ASP.NET Core authorization |
| Progressive disclosure / gateway exposure | Reciplex session options + gateway tools |
| Visibility filtering and out-of-scope = unknown | `McpToolCatalog` |
| Account resolution, versions, partial updates, domain error mapping | Reciplex helpers |
| List continuation | Sensible tool-specific continuation values (natural ordering keys/names or numeric search offsets) |
| Domain authorization and persistence | Existing domain services |

Target flow:

```
ASP.NET Core pipeline (auth / rate limiting / host + origin policy)
  └─ MapReciplexMcp("/api/v1/mcp").RequireAuthorization()        [Reciplex endpoint]
       └─ McpServer                                                [SDK]
            ├─ ConfigureSessionOptions (per HTTP request)          [Reciplex]
            │    gateway => gateway tools
            │    direct  => scope-visible workflow tools
            ├─ SDK authorization filters ([RequireMcpScope])       [SDK + Reciplex attribute]
            ├─ McpToolErrorFilter                                  [Reciplex]
            └─ SDK dispatch
                 ├─ gateway tools: search/list/get/invoke          [Reciplex]
                 └─ workflow tools (24 SDK tools)                  [Reciplex]
                      ├─ domain services
                      └─ Reciplex helpers
```

Use SDK primitives — tool attributes, `McpServerTool`, options, and request filters — for
protocol handling, schemas, binding, and results.

### Tool authoring rules

- One tool per class: each `[McpServerToolType]` class contains a single ordinary
  `[McpServerTool]` method and a single tool `ToolName`. Do not group multiple tools in one
  class and do not use partial classes to split one tool. Follow the `Gateway` pattern
  (`ListToolsTool`, `GetToolTool`, `InvokeToolTool`), one file/class per tool. Annotations
  come from SDK `McpServerTool` properties (`ReadOnly`, `Destructive`, `Idempotent`,
  `OpenWorld`, `Title`).
- Every workflow tool declares `[McpToolCategory]`, `[RequireMcpScope(...)]`, and a
  non-empty `[Description]`. Discovery uses the SDK description and category; there is no
  custom summary/keywords metadata.
- Inputs are typed DTO classes (`required`/`init` properties, camelCase via shared MCP JSON
  options) with `[Description]`/schema constraints and
  `[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]`. Use omission rather
  than null for optional fields.
- Validate inputs with FluentValidation. Reuse existing domain argument validators when
  their rules align with the tool contract (for example `CreateUserArgsValidator` and
  `UpdateUserArgsValidator` for account display names, made public for MCP reuse); do not
  duplicate those rules with manual `if` checks. Fields handled entirely by a domain
  method can rely on that method's `ValidationFailureResult.Errors` and be mapped to
  `validation_error` by the tool; other aligned fields may be validated before calling
  the domain. For tool-only fields with no matching domain validator, use FluentValidation
  in the MCP layer (for example `AccountVersionValidator` and delete display-name
  matching). Any length constraint in MCP validation must reference shared constants in
  the database domain object (such as `UserDbObject.DisplayNameMaxLength`) rather than
  hardcoding values.
- Outputs are typed DTO classes matching the shared shapes. With `UseStructuredContent =
  true`, the SDK emits `structuredContent` and the compact JSON text block.
- Tool classes depend only on domain services and typed DTOs; database and HTTP plumbing
  stay behind domain services. Special SDK parameters (`ClaimsPrincipal`,
  `RequestContext<CallToolRequestParams>`, `CancellationToken`, DI services) stay out of
  generated input schemas.
- Tool methods return typed results or throw `McpToolException`; `McpToolResultMapper`
  builds the error tool result. Unexpected exceptions become `internal_error` with logging;
  request cancellation is rethrown.

---

## 3. Product contract

### 3.1 Tool UX principles

- Tools are workflow-shaped over `IUsersService`, `IRecipeBooksService`, `IRecipesService`,
  and `ISearchIndexFacade`; never loop back through HTTP controllers.
- Hide HTTP plumbing: no `If-Match`, ETag syntax, Sqids internals, `after-id`/`before-id`,
  or split search `hits`/`books`/`recipes`.
- Return stable MCP result shapes, not controller DTOs.
- Versioned resource reads return an opaque `version`; mutations require it. Partial
  updates merge supplied fields under that version. Access-entry transitions hide
  concurrency behind a server-side bounded read-modify-write retry loop.
- Account selection is ergonomic: optional `account` argument, implicit when the
  authenticated identity has exactly one account, explicit errors otherwise.
- Use progressive disclosure: default `tools/list` exposes only four small gateway tools
  (`search_tools`, `list_tools`, `get_tool`, `invoke_tool`). Discovery is scope-filtered;
  invocation enforces the target scope again.

### 3.2 MCP surface basics

A `tools/list` entry has `name` (unique lowercase `snake_case`), `title`, `description`,
`inputSchema` (SDK-generated JSON Schema 2020-12; unknown arguments rejected at runtime),
`outputSchema` (SDK-generated success shape), and `annotations` (`title`, `readOnlyHint`,
`destructiveHint`, `idempotentHint`, `openWorldHint`).

All tools have `openWorldHint: false`. Read tools are `readOnlyHint: true`,
`destructiveHint: false`, `idempotentHint: true`. Other annotations are specified per tool
below.

Every `tools/call` returns standard MCP fields:

```json
{
  "content": [{ "type": "text", "text": "<compact JSON of structuredContent>" }],
  "structuredContent": { "...": "..." },
  "isError": false
}
```

- `structuredContent` is authoritative and conforms to the tool's `outputSchema`.
- `content` is one text block with compact JSON of the same object.
- Failures use the same shape with `isError: true` and `ErrorEnvelope`.
Each tool's `outputSchema` is the SDK-generated success shape; failures still return
`isError: true` with `ErrorEnvelope` without advertising a separate error branch.

**Protocol errors vs tool errors.** Authentication, malformed JSON-RPC, malformed
`tools/call` params, and unknown directly-advertised tool names use HTTP/JSON-RPC protocol
errors (for example `-32602` for an unknown tool in `direct` mode). Known tools report
domain failures, invalid arguments, permission problems, and gateway lookup failures as
tool results with `isError: true` and a stable error code.

**v1 surface:** tools only — no resources, prompts, completions, elicitation, sampling, or
task-augmented execution. Calls are synchronous; deletions return a queued status. The
advertised list is static per connection (`listChanged: false`) and returned in one page:
four tools in `gateway` mode, scope-permitted workflow tools in `direct` mode (24 with all
scopes).

### 3.3 Account context

Authentication identifies `(authority, subject)`; Reciplex resources belong to local
accounts.

Every account-scoped workflow tool accepts optional `account: string`. It is in the tool's
`inputSchema` but omitted from the short signatures below. `list_my_accounts` and
`create_account` are the only workflow tools without it.

- Explicit `account`: must belong to the authenticated identity. Missing, foreign, or
  invalid accounts return `not_found` (never reveal another identity's account).
- Omitted, one account: use it implicitly.
- Omitted, zero accounts: `account_required`, with
  `details.suggestedTool: "create_account"`.
- Omitted, multiple accounts: `account_ambiguous`, with `details.accounts` containing only
  the caller's own `{ accountKey, displayName }` summaries.

### 3.4 Versions and concurrency

- Resource-detail reads and list entries include `version` for accounts, books, and
  recipes; callers copy it verbatim into later mutations.
- Search results are references, not versioned records; call `get_recipe`/`get_book`
  before mutating.
- Account/book/recipe updates and deletes, and book share-link mutations, take the observed
  `version`.
- Partial updates read the current record, check the supplied version, merge provided
  fields, and write with the same version; concurrent writes are still rejected by the
  domain layer.
- Stale versions return `version_conflict` with `details.currentVersion` when the caller
  can read the resource.
- Access-entry transitions (`approve_book_access`, `deny_book_access`,
  `revoke_book_access`, `withdraw_book_access`) take/return no version. The server re-reads,
  applies the target state, and retries on internal contention; if the entry disappears
  during the race, the call returns `not_found`. `request_book_access` is idempotent and
  returns an existing entry unchanged.

### 3.5 Lists and pagination

- `list_my_accounts` returns all accounts for the caller, matching `UsersController`; it
  takes no `limit` or `cursor`.
- Other list/search tools that bound results take `limit` and an optional continuation
  value (`cursor` for key-ordered lists, `offset` for relevance search), returning a page
  shape with the next continuation value omitted when exhausted.
- Continuation values are sensible tool-specific values: natural ordering keys/names
  already in the data (for example the last tool name for `list_tools` and natural
  resource keys for ordered lists), or numeric search offsets. Malformed continuation
  values return `validation_error`.
- No totals are promised. A page may be empty with no next continuation value.
- Defaults/ranges: list tools `limit: 25` (1–100); `list_tools` `limit: 25` (1–50);
  `search_library` `limit: 10` (1–100); `search_tools` `limit: 5` (1–10). Sort order is
  deterministic and documented per tool.

### 3.6 Mutation and creation behavior

- Partial updates reject calls that omit every mutable field.
- Creates are not idempotent and accept no idempotency key in v1; clients reconcile
  duplicates after ambiguous failures. `request_book_access` is the one idempotent mutating
  workflow.
- Deletions are immediate-hide, asynchronous-purge. Delete tools return plain success;
  their descriptions state that deletion is queued and the tool annotations remain
  destructive.
- Destructive tools rely on `destructiveHint`, observed versions, and client confirmation.
  Only `delete_account` additionally requires the resolved account's current display name
  on the server.
- Field strings are not nullable; omit to leave unchanged, or pass `""` where allowed.
- Timestamps are ISO 8601 UTC strings. Keys and versions are opaque strings; continuation
  values are tool-specific natural keys/names or numeric search offsets.

### 3.7 Errors

Tool failures use a normal MCP tool result with `isError: true`:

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
| `validation_error` | Invalid/missing fields, unknown input field, bad continuation value, mismatched account display name |
| `not_found` | Missing or inaccessible resource/account/share target |
| `forbidden` | Visible resource, insufficient book permission |
| `insufficient_scope` | Caller lacks a required capability on an otherwise available call; hidden out-of-scope tools report `unknown_tool` instead |
| `account_required` / `account_ambiguous` | Account resolution needs explicit input |
| `version_conflict` | Stale version on an account/book/recipe or book share-link mutation |
| `search_unavailable` | Search disabled; suggest list tools |
| `unknown_tool` | Gateway named no permitted catalog entry (nonexistent or out of scope); include close permitted suggestions |
| `rate_limited` / `internal_error` | Rate limit or unexpected failure reported as a tool error |

Stable `details` fields:

- `validation_error`: `{ "issues": [{ "path": "field.name", "message": "..." }] }` (or
  `{ "field": "...", "message": "..." }` for a single simple issue).
- `version_conflict`: `{ "resource": "account" | "book" | "recipe", "key": "...",
  "currentVersion": "..." }`; `currentVersion` present only when readable.
- `unknown_tool`: `{ "suggestions": ["name_1", "name_2"] }` (1–5 names when any are close).
- `account_required`: `{ "suggestedTool": "create_account" }`.
- `account_ambiguous`: `{ "accounts": [{ "accountKey": "...", "displayName": "..." }] }`.

Every tool can return `validation_error`, `rate_limited`, and `internal_error`;
`insufficient_scope` applies only to a visible call missing another required capability;
account-scoped tools can also return `account_required`/`account_ambiguous`. Each tool
lists its additional expected errors.

Errors must not leak whether an inaccessible book exists or expose other identities'
account details.

### 3.8 Scopes and catalog visibility

A token must carry a tool's required scope to discover and invoke it. Tools requiring an
ungranted scope are treated as nonexistent: omitted from discovery, and gateway lookups
return `unknown_tool` without revealing the name exists.

| Scope | Tools |
| --- | --- |
| `users:read` | `list_my_accounts` |
| `users:read` + `users:write` | `create_account`, `update_account`, `delete_account` |
| `books:read` | `list_books`, `get_book`, `list_recipes`, `get_recipe`, `search_library` |
| `books:read` + `books:write` | `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`, `disable_book_share_link`, `create_recipe`, `update_recipe`, `delete_recipe` |
| `books:read` + `book-access:manage` | `list_book_access`, `approve_book_access`, `deny_book_access`, `revoke_book_access` |
| `share-requests:read` | `check_book_access` |
| `share-requests:write` | `request_book_access`, `withdraw_book_access` |

- Gateway tools require only an authenticated MCP session. Their metadata is filtered to
  permitted workflow tools; `invoke_tool` checks the target scope again.
- In `direct` mode, `tools/list` advertises only scope-permitted workflow tools. A direct
  `tools/call` to a non-advertised workflow name is an unknown MCP tool and uses the
  standard JSON-RPC protocol error.
- `search_tools`/`list_tools` omit out-of-scope tools entirely. `get_tool`/`invoke_tool`
  return `unknown_tool` for both nonexistent names and real names lacking scope, with
  suggestions drawn only from permitted tools.
- Catalog results and `tools/list` remain static for the connection because bearer scopes
  do not change mid-session.

### 3.9 Descriptor guidance

- Descriptions state what a tool does and its main constraint in one or two sentences;
  bounds, enums, defaults, and formats live in JSON Schema.
- Discovery order is recommended, not enforced; callers knowing a tool name may call
  `invoke_tool` directly, and `get_tool` is optional help.
- No “setup” call is required beyond account resolution. No multi-step orchestration
  scripts in descriptions; errors carry enough structure to recover.
- Lists return entry shapes; full recipe content (`details`) comes from `get_recipe`. Books
  use one shape for list and detail. Versioned mutations return the updated resource with
  its new version; access-entry mutations return the updated entry without concurrency
  state.
- Clients are responsible for human confirmation of destructive operations using MCP
  annotations; only account deletion additionally enforces a matching display name.

---

## 4. Progressive disclosure and shared shapes

### 4.1 Gateway tools

In default `gateway` mode, `tools/list` exposes exactly:

| Tool | Inputs | Returns |
| --- | --- | --- |
| `search_tools` | `query?`, `category?`, `limit?` (1–10, default 5) | Category overview, or compact matches: `name`, `category`, `summary` (SDK description), `annotations` — no schemas/full descriptions |
| `list_tools` | `category?`, `limit?` (1–50, default 25), `cursor?` | Paginated compact summaries of scope-permitted workflow tools |
| `get_tool` | `name` | One scope-permitted workflow tool's full descriptor |
| `invoke_tool` | `name`, `arguments` | Same result/error envelope as directly invoking that tool |

Discovery flow: `search_tools` with no filters returns only category names/summaries/counts;
`search_tools` with query/category or `list_tools` returns compact matching summaries;
`get_tool` loads one schema; `invoke_tool` executes. Empty/omitted/whitespace-only
`search_tools` filters must not dump the catalog; enumerating everything is `list_tools`'s
job. Matching is deterministic over name, category, and SDK description — no embeddings
or external calls.

Gateway semantics:

- `search_tools`, `list_tools`, `get_tool` are read-only and idempotent.
- `invoke_tool` is conservatively `readOnlyHint: false`, `destructiveHint: true`,
  `idempotentHint: false`, `openWorldHint: false` because it can delegate to destructive
  tools. Matched tools still expose their own annotations.
- `invoke_tool` resolves only scope-permitted workflow catalog names, validates arguments
  against the same input schema, and uses the exact same handler, authorization, versioning,
  and error mapping as native exposure. It never proxies arbitrary tools.
- Unknown names return `unknown_tool` with 1–5 suggestions; malformed arguments return
  `validation_error`.
- Discovery and invocation require the same authentication as any MCP call. Catalog
  metadata is filtered by scope; every invocation still enforces account, scope, and
  resource authorization.

Exposure option `Reciplex:Mcp:ToolExposure`:

- `gateway` (default): advertise only the four gateway tools.
- `direct`: advertise the caller's scope-permitted workflow tools natively with the same
  descriptors and handlers; gateway tools are not listed. Useful for clients supporting
  large tool lists or inspection.
- Hybrid mode and client-driven `tools/list_changed` activation are future options, not
  part of v1.

Catalog categories:

| Category | Summary | Tools |
| --- | --- | --- |
| `accounts` | Inspect and manage your local accounts. | `list_my_accounts`, `create_account`, `update_account`, `delete_account` |
| `books` | Browse and manage recipe books and share links. | `list_books`, `get_book`, `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`, `disable_book_share_link` |
| `recipes` | Browse and manage recipes. | `list_recipes`, `get_recipe`, `create_recipe`, `update_recipe`, `delete_recipe` |
| `discovery` | Search accessible books and recipes. | `search_library` |
| `sharing` | Request and manage book access. | `check_book_access`, `request_book_access`, `withdraw_book_access`, `list_book_access`, `approve_book_access`, `deny_book_access`, `revoke_book_access` |

### 4.2 Shared result shapes

JSON objects with camelCase keys, published inside each tool's `outputSchema`. C# DTOs use
classes with `required`/`init` properties.

```ts
interface Page<T> {
  items: T[];
  nextCursor?: string; // omitted when no next page
}

interface SearchResultPage {
  items: SearchResultItem[];
  nextOffset?: number; // omitted when no next page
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
    shareUrl?: string; // present only when enabled and caller mayShare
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

- `name`: non-empty, max 128 chars (book/recipe); `displayName`: max 64 chars.
- `shortDescription`: 0–256 chars.
- `details`: 0–1,048,576 chars.
- `shareKey`: non-empty string (for `check_book_access`/`request_book_access`).
- IDs and `version` are opaque; do not parse or construct them. Continuation values are
  natural keys/names or numeric search offsets. Access entries expose no version.
- All tool inputs reject unknown fields via SDK binding and `McpArgumentValidator`.

---

## 5. Gateway and core-completion design

### 5.1 `search_tools`

Input `{ query?: string (<=200 chars), category?: one of five, limit?: integer = 5
(1–10) }`. Blank/whitespace `query` counts as omitted.

- With neither query nor category: `{ mode: "overview", categories: [{ name, summary,
  toolCount }] }` for categories containing at least one permitted tool, no tool names.
- Otherwise: `{ mode: "matches", matches: ToolSummary[], hasMore: boolean }`.
- Filter to caller-permitted tools before counting, matching, and applying `limit`.
- Ranking: exact name match, then name prefix/substring match, then description
  matches; tie by name ascending. No pagination cursor.
- `validation_error` for bad category/limit/query type.
- Annotations: read-only, non-destructive, idempotent, closed-world.

Discovery metadata uses standard SDK fields: `name`, `category` from `[McpToolCategory]`,
SDK `title`, and SDK `description`. Do not add custom summary/keywords metadata. Gateway
`list_tools` publishes the SDK description as the compact `summary` without full
schemas; `get_tool` loads the full descriptor.

### 5.2 List continuation

Continuation values are plain tool-specific values rather than encoded tokens:

- `list_tools`: cursor is the last returned tool name, resolved by name comparison
  (existing behavior); invalid cursors return `validation_error`.
- Workflow lists that paginate use natural resource ordering keys and deterministic
  ordering.
- `search_library`: uses numeric `offset` input and `nextOffset` output; callers may
  change query/filter parameters between pages.
- `list_my_accounts`: no pagination; return all accounts like `UsersController`.

### 5.3 Options and Host wiring

Bind `Reciplex:Mcp` options owned by `Reciplex.Server.Mcp` (Host supplies configuration):

- `Enabled`: gates endpoint registration.
- `Audience`: existing OIDC/JWT audience.
- `ToolExposure`: `gateway` (default) | `direct`.
- `PublicBaseUrl`: validated absolute `http`/`https` URL when MCP is enabled; normalized
  trailing slashes; used by share URL construction with URL-encoded path segments.

`AddReciplexMcp(IConfiguration)` (or an options-based overload) registers options,
validators, catalog, gateway tools, `McpToolResultMapper`, and future helpers. `ConfigureSessionOptions` runs per stateless request with `HttpContext` and sets
`ToolCollection`:

- `gateway`: gateway tool instances only.
- `direct`: workflow tools visible to the caller via `McpToolCatalog` (same instances
  passed to `.WithTools(...)`/registration).

Apply `list_tools` filtering through catalog visibility; `ConfigureSessionOptions` setting
the collection is primary so the SDK's lookup never sees hidden tools. Keep
`McpToolCatalog` as the single visibility authority using `IAuthorizationService` over
tool metadata requirements/attributes. `McpToolErrorFilter` remains the error-mapping hook.

### 5.4 Result and schema contracts

- Workflow tool schemas are generated by the SDK from method parameters/DTOs.
  Snapshot-check generated schemas (camelCase, required, defaults, bounds, descriptions).
  Do not post-process or wrap SDK descriptors.
- Unknown-field rejection: SDK/System.Text.Json binder + `[JsonUnmappedMemberHandling]`;
  shared `McpArgumentValidator.RejectUnknownArguments` handles workflow tool arguments.
  `McpArgumentValidator.ThrowIfInvalid` maps FluentValidation failures to stable
  `validation_error` details with camelCase field names. Reuse existing domain validators
  where they align (`CreateUserArgsValidator`, `UpdateUserArgsValidator`); use MCP
  FluentValidation validators for tool-only fields (account version, delete display-name match)
  and reference database length constants (such as `UserDbObject.DisplayNameMaxLength`)
  instead of duplicating bounds. `ValidationFailureResult` carries the validator's
  `Errors` dictionary; MCP tools map those errors to stable camelCase
  `validation_error` details instead of replacing them with generic messages. Schema
  conformance tests cover the rest.
- `outputSchema` is the SDK-generated success shape. Failures still use the `ErrorEnvelope`
  in `structuredContent` with `isError: true`; no advertised `anyOf` error branch.
- `invoke_tool` returns the target `CallToolResult` unchanged (already implemented).
- Error mapping covers all taxonomy codes and stable details; `McpToolResultMapper` keeps
  content/structured parity and cancellation pass-through.

### 5.5 Domain helpers to add

Add these in `Reciplex.Server.Mcp` as domain helpers:

- `McpAccountResolver` (implemented in `Accounts/`): an explicit `account` is parsed with
  `IStringIdProvider` and checked with `IUsersService.CheckAuthorizationAsync(authority,
  subject, userId)`; invalid keys, `UserNotFoundResult`, and `ForbiddenResult` map to
  `not_found` without revealing foreign accounts. When `account` is omitted, use
  `IUsersService.GetUsersBySubjectAsync` to enforce the zero/one/multiple account matrix.
  Never trust a client-supplied key without membership check. Uses
  `ClaimsPrincipal.RequireOpenIdConnectCredentials()` from
  `Reciplex.Server.AccessControl.Authorization` (shared extension; no MCP-specific
  identity type).
- Partial-update merge helpers and conflict `currentVersion` read policy: prefer
  `ConflictResult.CurrentConcurrencyTag` when the domain operation already read it; otherwise
  re-read only if the caller can read the resource, and never include a foreign resource's
  version.
- Domain-result-to-error mapper and `McpToolException` factories for every stable code.
- `McpPublicUrlBuilder` + `PublicBaseUrl` startup validation.
- Access-entry status mapping `(Reviewed, MayViewBook, MayEditBook)` →
  `pending | approved | denied` and `mayEdit` (only true for approved edit access).
- Gateway search ranking/category logic.

---

## 6. Workflow tool catalog and domain dependencies

All 24 workflow tools use account resolution from the core and the scope mapping in §3.8.
Creation/mutation annotations and rules are as specified in §7.

| Category | Tool | Scope | Primary domain call(s) |
| --- | --- | --- | --- |
| accounts | `list_my_accounts` | `users:read` | `IUsersService.GetUsersBySubjectAsync` |
| accounts | `create_account` | `users:read` + `users:write` | `IUsersService.CreateUserAsync` |
| accounts | `update_account` | `users:read` + `users:write` | `GetUserAsync` + `UpdateUserAsync` |
| accounts | `delete_account` | `users:read` + `users:write` | `QueueUserDeleteAsync` |
| books | `list_books` | `books:read` | `IRecipeBooksService.ListRecipeBooksAsync` |
| books | `get_book` | `books:read` | `GetRecipeBookAsync` |
| books | `create_book` | `books:read` + `books:write` | `CreateRecipeBookAsync` |
| books | `update_book` | `books:read` + `books:write` | `GetRecipeBookAsync` + `UpdateRecipeBookAsync` |
| books | `delete_book` | `books:read` + `books:write` | `QueueRecipeBookDeleteAsync` |
| books | `rotate_book_share_link` | `books:read` + `books:write` | `UpdateShareKeyAsync(Regenerate)` |
| books | `disable_book_share_link` | `books:read` + `books:write` | `UpdateShareKeyAsync(Clear)` |
| recipes | `list_recipes` | `books:read` | `ListRecipesAsync` |
| recipes | `get_recipe` | `books:read` | `GetRecipeAsync` |
| recipes | `create_recipe` | `books:read` + `books:write` | `CreateRecipeAsync` |
| recipes | `update_recipe` | `books:read` + `books:write` | `GetRecipeAsync` + `UpdateRecipeAsync` |
| recipes | `delete_recipe` | `books:read` + `books:write` | `QueueRecipeDeleteAsync` |
| discovery | `search_library` | `books:read` | `ISearchIndexFacade.SearchAsync` |
| sharing | `check_book_access` | `share-requests:read` | access status query + entry data |
| sharing | `request_book_access` | `share-requests:write` | `RequestShareAccessAsync` + idempotent retry |
| sharing | `withdraw_book_access` | `share-requests:write` | `WithdrawShareAccessAsync` + retry |
| sharing | `list_book_access` | `books:read` + `book-access:manage` | access-entry list/search |
| sharing | `approve_book_access` | `books:read` + `book-access:manage` | access-entry transition method |
| sharing | `deny_book_access` | `books:read` + `book-access:manage` | access-entry transition method |
| sharing | `revoke_book_access` | `books:read` + `book-access:manage` | access-entry transition method |

### Domain prerequisites

Fix these in `Reciplex.Server.Database` before or with the relevant tool phase so MCP tools
stay clean and testable:

1. **Recipe list versions.** `RecipeListEntryDao` lacks `ConcurrencyTag`, but
   `RecipeSummary` requires `version`. Add it to the projection/DAO/query or a dedicated
   list projection.
2. **Account ordering.** `GetUsersBySubjectAsync` is unordered; `list_my_accounts`
   promises stable creation order. Add `OrderBy(u => u.Id)`.
3. **Access-entry listing.** `ListUsersWithShareAccess` is unordered and lacks entry
   id/creation timestamp; `RecipeBookUserPermissionsDao` has no entry identity. Add entry
   id/created data and deterministic creation order (or bounded list/paging) so
   `list_book_access` can filter status, paginate, and map `collaboratorKey`.
4. **Access-entry status data.** `RecipeBookAccessRequestStatus` lacks `MayEditBook`
   needed by `check_book_access` for approved entries. Extend the status result or add a
   focused query; keep existing HTTP response mapping unchanged.
5. **Access-entry transitions with retry.** Add explicit domain methods for
   approve/deny/revoke (plus retry for request/withdraw unique/delete races) that verify
   `mayManageAccess`, run a bounded read-modify-write retry over the entry concurrency tag,
   never reset `Reviewed` to false, return updated entry DAO (or revoked marker), return
   `not_found` if the entry disappears, reject owners/unknown targets as `not_found`, and
   keep `UpdateUsersShareAccessAsync` HTTP behavior unchanged unless shared internals are
   safe.
6. **Idempotent request/withdraw races.** `RequestShareAccessAsync` may return
   `ConflictResult` on concurrent duplicate; retry internally and return the existing
   entry. `WithdrawShareAccessAsync` retries internally; if the entry disappears, return
   `not_found`.
7. **Search result mapping.** Confirm query/filter/limit validation and search
   continuation/filter handling (numeric offset input and next offset output). Ensure
   `BookNotFoundResult` covers inaccessible book filters without leaking which key failed.
   Map hits to unified items in relevance order using returned history/lookup lists.
8. **Book/recipe deletion/version mapping.** No new domain method is required if tools use
   existing queue methods with concurrency tags, but conflict current-version re-reads must
   use domain read methods so inaccessible resources stay `not_found`.

---

## 7. Tool reference

All IDs are opaque strings. All Books, Recipes, Discovery, and Sharing workflow tools plus
`update_account`/`delete_account` accept optional `account` as in §3.3. `list_my_accounts`
and `create_account` do not. Errors listed are in addition to shared errors. Unless noted,
annotations are `readOnlyHint: false`, `destructiveHint: false`, `idempotentHint: false`,
`openWorldHint: false`.

### Gateway tools

#### `search_tools`

- **Input:** `{ query?: string (<=200 chars), category?: "accounts" | "books" | "recipes" | "discovery" | "sharing", limit?: integer = 5 (1–10) }`
- **Returns:** overview `{ mode: "overview", categories: [{ name, summary, toolCount }] }`
  or matches `{ mode: "matches", matches: ToolSummary[], hasMore: boolean }`.
- **Rules/errors:** per §5.1; `validation_error` for invalid category/limit/query type.
- **Annotations:** read-only, non-destructive, idempotent, closed-world.

#### `list_tools`

- **Description:** List all workflow tools permitted for the current caller without
  searching; compact summaries with pagination, no schemas.
- **Input:** `{ category?: one of five, limit?: integer = 25 (1–50), cursor?: string }`
- **Returns:** `ToolListPage` in name ascending order; `nextCursor` is the last returned
  tool name; invalid cursor returns `validation_error`.
- **Annotations:** read-only, non-destructive, idempotent, closed-world.

#### `get_tool`

- **Input:** `{ name: string }`
- **Returns:** `{ name, category, title, description, inputSchema, outputSchema, annotations }`
- **Rules:** looks up only static workflow catalog; gateway names are not entries. A real
  catalog tool whose required scope is missing is indistinguishable from nonexistent and
  returns `unknown_tool` with 1–5 permitted suggestions. Does not execute.
- **Errors:** `unknown_tool`.
- **Annotations:** read-only, non-destructive, idempotent, closed-world.

#### `invoke_tool`

- **Input:** `{ name: string, arguments: object }`
- **Returns:** target result unchanged — same `content`, `structuredContent`, `isError`;
  never rewrap.
- **Rules/errors:** resolves only scope-permitted workflow catalog names; missing/out-of-
  scope names return `unknown_tool` with permitted suggestions; validates `arguments`
  against target `inputSchema` including `account`; same `validation_error` as direct calls;
  runs same handler/authorization/versioning/error mapping; never proxies arbitrary tools.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`,
  `openWorldHint: false`.

### Accounts

#### `list_my_accounts`

- **Description:** List local accounts belonging to the authenticated identity, with versions.
  Accounts are returned oldest first; an empty list means no local account exists yet.
- **Input:** `{}` (no `account`, `limit`, or `cursor`).
- **Returns:** `AccountSummary[]`; only accounts mapped to `(authority, subject)`; stable
  creation order (oldest first); empty list when none (never `account_required`).
- **Errors:** none beyond shared. **Annotations:** read-only/idempotent.

#### `create_account`

- **Description:** Create a new local account for the authenticated identity.
- **Input:** `{ displayName: string (1–64 chars) }` (no `account`).
- **Returns:** `AccountSummary` (new account and initial version).
- **Rules:** associated with authenticated identity; no idempotency key, retry may create
  another account.
- **Errors:** `validation_error` for blank/oversized display name.

#### `update_account`

- **Description:** Update a local account's display name under its observed version.
- **Input:** `{ version: string, displayName: string (1–64 chars) }` plus account context.
- **Returns:** `AccountSummary` with new version.
- **Rules/errors:** resolves per account context (foreign explicit account → `not_found`);
  requires observed `version`; `not_found`, `version_conflict`, `validation_error`.

#### `delete_account`

- **Description:** Queue a local account and its owned content for deletion; requires the
  account display name and observed version.
- **Input:** `{ version: string, displayName: string (1–64 chars) }` plus account context;
  `displayName` must exactly match the resolved account's current display name.
- **Returns:** plain success.
- **Rules/errors:** missing or mismatched `displayName` → `validation_error`; account
  hidden immediately, owned books/recipes/access entries purged asynchronously; no MCP
  undo; `not_found`, `version_conflict`, `validation_error`.
- **Annotations:** `readOnlyHint: false`, `destructiveHint: true`, `idempotentHint: false`,
  `openWorldHint: false`.

### Books

#### `list_books`

- **Input:** `{ limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<Book>` for books owned by the resolved account and books with approved
  access only; stable creation order (oldest first); same `Book` shape as `get_book`;
  `sharing.shareUrl` present only when sharing enabled and caller has `mayShare`.
- **Errors:** none beyond shared. **Annotations:** read-only/idempotent.

#### `get_book`

- **Input:** `{ bookKey: string }` plus account context.
- **Returns:** `Book`; `sharing.shareUrl` only when enabled and caller has `mayShare`,
  otherwise only `sharing.enabled`. Missing/inaccessible books return `not_found` without
  revealing existence.
- **Errors:** `not_found`. **Annotations:** read-only/idempotent.

#### `create_book`

- **Input:** `{ name: string (1–128 chars), shortDescription: string (0–256 chars) }` plus account context.
- **Returns:** `Book` for new book (owner permissions, sharing disabled, initial version).
- **Rules:** both fields required; `shortDescription` may be empty; resolved account owns
  it.
- **Errors:** `validation_error`.

#### `update_book`

- **Input:** `{ bookKey: string, version: string, name?: string (1–128), shortDescription?: string (0–256) }` plus account context; at least one mutable field required.
- **Returns:** `Book` with new version.
- **Rules/errors:** verify supplied version, merge supplied fields, preserve omitted
  fields; requires `mayEdit`; no fields → `validation_error`; stale version →
  `version_conflict` with current version; `not_found`, `forbidden`,
  `version_conflict`, `validation_error`.

#### `delete_book`

- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** plain success.
- **Rules/errors:** requires `mayDelete`; book and recipes disappear from reads/lists/
  search immediately, purge asynchronously; share links/access entries stop working;
  no server-side `confirm`; `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

#### `rotate_book_share_link`

- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** `Book` with new version and `sharing: { enabled: true, shareUrl: "https://<host>/books/<bookKey>/invitation/<shareKey>" }`.
- **Rules/errors:** requires `mayManageAccess`; enables or rotates share key; previous
  URLs invalid immediately, existing collaborator entries unaffected; URL built from
  canonical `Reciplex:Mcp:PublicBaseUrl` with URL-encoded path segments; raw share key is
  not a separate field; treat URL as bearer credential; `not_found`, `forbidden`,
  `version_conflict`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

#### `disable_book_share_link`

- **Input:** `{ bookKey: string, version: string }` plus account context.
- **Returns:** `Book` with new version and `sharing: { enabled: false }` (no `shareUrl`).
- **Rules/errors:** requires `mayManageAccess`; clears share key; future requests with old
  keys fail, existing approved entries remain valid, existing pending requests remain
  reviewable; `not_found`, `forbidden`, `version_conflict`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

### Recipes

#### `list_recipes`

- **Input:** `{ bookKey?: string, limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<RecipeSummary>`; without `bookKey`, recipes from all viewable books;
  with `bookKey`, restricted and `not_found` if missing/inaccessible; stable creation order
  (oldest first); deleted/queued-deletion books excluded.
- **Errors:** `not_found` when `bookKey` supplied. **Annotations:** read-only/idempotent.

#### `get_recipe`

- **Input:** `{ recipeKey: string }` plus account context.
- **Returns:** `RecipeView` with full details, book key, permissions, version;
  `permissions.mayEdit` indicates update/delete permission; `not_found` when missing,
  deleted, or book inaccessible.
- **Errors:** `not_found`. **Annotations:** read-only/idempotent.

#### `create_recipe`

- **Input:** `{ bookKey: string, name: string (1–128), shortDescription: string (0–256), details: string (0–1,048,576) }` plus account context.
- **Returns:** `RecipeView` (new recipe, `mayView: true`, `mayEdit: true`, initial version).
- **Rules/errors:** all fields required, descriptions/details may be empty; book must be
  visible and editable (visible read-only → `forbidden`; missing/inaccessible →
  `not_found`); details stored as markdown document; `not_found`, `forbidden`,
  `validation_error`.

#### `update_recipe`

- **Input:** `{ recipeKey: string, version: string, name?: string (1–128), shortDescription?: string (0–256), details?: string (0–1,048,576) }` plus account context; at least one mutable field required.
- **Returns:** `RecipeView` with new version.
- **Rules/errors:** verify version, merge supplied fields, preserve omitted fields, write
  once; requires `mayEdit` (visible read-only → `forbidden`); no fields →
  `validation_error`; stale → `version_conflict` with current version; `not_found`,
  `forbidden`, `version_conflict`, `validation_error`.

#### `delete_recipe`

- **Input:** `{ recipeKey: string, version: string }` plus account context.
- **Returns:** plain success.
- **Rules/errors:** requires `mayEdit`; disappears from reads/lists/search immediately,
  purges asynchronously; no server-side `confirm`; `not_found`, `forbidden`,
  `version_conflict`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

### Search and discovery

#### `search_library`

- **Description:** Search recipes and books by relevance, returning unified typed items
  and a next offset.
- **Input:** `{ query: string (1–100, non-blank), bookKeys?: string[] (1–100), kinds?: ("recipe" | "book")[] (1–2, unique), limit?: integer = 10 (1–100), offset?: integer = 0 (0–1000) }` plus account context.
- **Returns:** `SearchResultPage` (`items` in relevance order, each tagged `kind`);
  `nextOffset` omitted when exhausted or when the next page would exceed offset 1000.
- **Rules/errors:** searches only viewable books; `bookKeys` restricts and returns
  `not_found` if any supplied book missing/inaccessible (do not reveal which); `kinds`
  defaults to both; disabled search → `search_unavailable` suggesting
  `list_recipes`/`list_books`; empty results are success with empty `items`; `offset`
  selects the page start in relevance order (0–1000); items have no version (call
  `get_recipe`/`get_book` before mutating); `search_unavailable`, `not_found` (book
  filter), `validation_error`.
- **Annotations:** read-only/idempotent.

### Sharing and access requests

Owners cannot directly grant access to arbitrary accounts. Workflow: share link → user
request → owner review. Tools operate only on existing entries; they do not add a
collaborator by key. Status derivation: `Reviewed: false` = pending; `Reviewed: true` with
view permission = approved; `Reviewed: true` without view permission = denied. `Reviewed`
is one-way and never resets to false. Transitions hide concurrency via bounded retry.

#### `check_book_access`

- **Input:** `{ bookKey: string, shareKey?: string }` plus account context.
- **Returns:** `AccessStatusView`.
- **Rules/errors:** non-owners only; owner gets `validation_error` directing to `get_book`;
  existing pending/approved entry returns status and `mayEdit` when approved (share key not
  required); with no entry, requires active matching `shareKey` else `not_found`; denied
  entry returns `not_found`; `status: "no_request"` means valid share key matched but no
  request exists; `not_found`, `validation_error`.
- **Annotations:** read-only/idempotent.

#### `request_book_access`

- **Input:** `{ bookKey: string, shareKey: string (non-empty) }` plus account context.
- **Returns:** `AccessStatusView` with status `"pending"` or `"approved"`.
- **Rules/errors:** idempotent; owner → `validation_error`; existing pending/approved
  returns current state unchanged without creating another; concurrent duplicate resolves
  to existing entry; denied entry → `not_found` blocking resubmission; otherwise requires
  active matching share key (wrong/disabled/missing book or key → `not_found` without
  revealing existence); creates pending entry (`Reviewed: false`); `not_found`,
  `validation_error`.
- **Annotations:** `idempotentHint: true`, not read-only/destructive.

#### `withdraw_book_access`

- **Input:** `{ bookKey: string }` plus account context.
- **Returns:** `{ bookKey: string, withdrawn: true }`.
- **Rules/errors:** requires existing pending/approved entry; removes entry entirely and
  immediately (access lost, no MCP undo); owner → `validation_error`; no entry/denied/
  inaccessible/unknown book → `not_found`; concurrent changes retried internally, if entry
  disappears → `not_found`; `not_found`, `validation_error`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

#### `list_book_access`

- **Input:** `{ bookKey: string, status?: "pending" | "approved" | "denied", limit?: integer = 25 (1–100), cursor?: string }` plus account context.
- **Returns:** `Page<AccessEntry>`.
- **Rules/errors:** requires `mayManageAccess` (visible book without permission →
  `forbidden`; missing/inaccessible → `not_found`); without `status`, all entries (owner
  not listed); filters: pending (`Reviewed: false`), approved (`Reviewed: true` and
  `mayView`), denied (`Reviewed: true` and no view); stable entry creation order;
  `mayEdit` true only for approved edit access; `not_found`, `forbidden`,
  `validation_error`.
- **Annotations:** read-only/idempotent.

#### `approve_book_access`

- **Input:** `{ bookKey: string, collaboratorKey: string, permission: "view" | "edit" }` plus account context.
- **Returns:** updated `AccessEntry`.
- **Rules/errors:** requires `mayManageAccess`; `collaboratorKey` must identify existing
  access entry for this book (owners/unknown users → `not_found`); works on pending,
  re-approves denied, changes permission on approved; sets `Reviewed: true` (never back to
  false), grants view, sets edit per `permission`; missing entry → `not_found`; concurrent
  changes retried; disappearing entry → `not_found`; `not_found`, `forbidden`.
- **Annotations:** not read-only/destructive/idempotent.

#### `deny_book_access`

- **Input:** `{ bookKey: string, collaboratorKey: string }` plus account context.
- **Returns:** updated `AccessEntry` with `status: "denied"`, `mayEdit: false`.
- **Rules/errors:** requires `mayManageAccess`; existing entry required (owners/unknown →
  `not_found`); sets `Reviewed: true`, removes view/edit permissions, keeps row so
  requests/withdraw treat it as unavailable; owner may re-approve or revoke; concurrent
  changes retried; disappearing entry → `not_found`; `not_found`, `forbidden`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

#### `revoke_book_access`

- **Input:** `{ bookKey: string, collaboratorKey: string }` plus account context.
- **Returns:** `{ bookKey: string, collaboratorKey: string, status: "revoked" }`.
- **Rules/errors:** requires `mayManageAccess`; removes any existing entry (pending,
  approved, denied) entirely and immediately (no undo); after removal user may request
  again if active share link exists; missing entry → `not_found`; concurrent changes
  retried; disappearing entry → `not_found`; `not_found`, `forbidden`.
- **Annotations:** `destructiveHint: true`, not read-only/idempotent.

---

## 8. Phased implementation plan

Each phase adds tools and helpers using the existing SDK/catalog structure.

### Phase 0 — Core gateway (done)

SDK integration, stateless endpoint, JWT/origin policy, `[RequireMcpScope]` authorization,
catalog/visibility authority, error mapping/filter, gateway `list_tools`/`get_tool`/
`invoke_tool`, gateway pass-through/parity tests, and validation/cancellation tests.

### Phase 1 — Complete the core gateway

- Add `search_tools` with overview/matches, deterministic ranking, permitted-only filtering,
  limit/category validation, and annotations; update gateway surface tests to four tools.
- Keep discovery metadata on standard SDK fields (title/description) and the
  `[McpToolCategory]` category only; do not add custom summary/keywords metadata.
- Keep `list_tools` pagination on its last-tool-name cursor.
- Bind `Reciplex:Mcp` options (`Enabled`, `Audience`, `ToolExposure`, `PublicBaseUrl`),
  validate `PublicBaseUrl`, implement `direct` exposure in `ConfigureSessionOptions`, and
  wire Host `AddReciplexMcp(builder.Configuration)`/`MapReciplexMcp()` gating.
- Use SDK-generated descriptors without post-processing; expand error
  factories/details and validation issue mapping; confirm unknown-field rejection for DTO
  inputs.
- Add `McpAccountResolver` and result/helper scaffolding needed by workflow phases.

Acceptance: default `tools/list` is exactly four gateway tools; direct mode lists only
scope-visible workflow tools; scope filtering holds at discovery and invocation;
out-of-scope is indistinguishable from unknown with permitted-only suggestions; gateway
errors are tool results; direct unknown tool is protocol error; `invoke_tool` pass-through
and context/cancellation parity hold; `list_tools` pagination holds; options/startup
validation covered.

### Phase 2 — Read/discovery tools

Implement `list_books`, `get_book`, `list_recipes`, `get_recipe`, `search_library`
(`list_my_accounts` and account ordering are already implemented). Apply domain
prerequisites 1 and 7; add list continuation where specified and unified search mapping.

Acceptance: read-only annotations; account implicit/explicit matrix; versions; stable
ordering; continuation/offset validation tests; `list_my_accounts` returns all
caller accounts without pagination; search disabled and book-filter errors; no schema
payloads in discovery results; search result mapping and relevance order.

### Phase 3 — Book/recipe mutations

Implement `create_book`, `update_book`, `delete_book`, `rotate_book_share_link`,
`disable_book_share_link`, `create_recipe`, `update_recipe`, `delete_recipe`. Add partial
merge behavior, conflict/`currentVersion` mapping, share URL builder, and deletion queued
results.

Acceptance: read-only/forbidden/not-found separation; partial updates preserve omitted
fields and reject all-omitted; stale conflicts include current version only when readable;
share URL encoding and permission gating; queued deletion hides immediately.

### Phase 4 — Sharing workflows

Apply domain prerequisites 3–6. Implement `check_book_access`, `request_book_access`,
`withdraw_book_access`, `list_book_access`, `approve_book_access`, `deny_book_access`,
`revoke_book_access`.

Acceptance: status derivation; one-way `Reviewed`; owner rejection; denied-entry behavior;
bounded retry with disappearing entry → `not_found`; no entry version in input/output;
collaborator key mapping; status filtering and pagination.

### Phase 5 — Finish

`create_account`, `update_account`, and `delete_account` (including display-name
confirmation enforcement) are implemented. Complete direct-exposure tests, annotation
completeness, error-table tests, end-to-end workflow test, docs/workflow examples, and
Host option validation.

Acceptance: all 24 catalog tools have valid descriptors/schemas/annotations and scopes;
`invoke_tool` and direct invocation share authorization/validation/error behavior; full
create → update → conflict → search → share → approve → revoke workflow passes.

---

## 9. Definition of done and guardrails

### Architecture guards

- All registered tool names are unique, valid MCP names, snake_case, not gateway names, and
  singletons in the catalog.
- Every workflow tool has SDK-generated schema, SDK annotations, structured output,
  validated metadata (category and non-empty description), and exactly one declarative
  `[RequireMcpScope]` source for its accepted scopes.
- One tool per `[McpServerToolType]` class (a single `[McpServerTool]` method and
  `ToolName` per class, no grouped multi-tool classes or partial classes), following the
  `Gateway/` pattern.
- Tool classes depend only on domain services and typed DTOs; database and HTTP plumbing
  stay behind domain services.
- List and call use the same permission authority (`McpToolCatalog`): table-driven parity
  tests cover every scope combination.
- Gateway `tools/list` is exactly the four gateway tools; direct `tools/list` is only
  scope-visible workflow tools.

### Behavioral tests

- Discovery/invocation scope matrix; out-of-scope = nonexistent; suggestions only from
  permitted tools; gateway `invoke_tool` result/error parity and unchanged pass-through.
- `search_tools` overview vs matches, deterministic ranking, no schemas; `list_tools`
  pagination via natural last-tool-name cursor; `get_tool` schema loading without
  execution; token footprint (gateway list = 4 tools).
- Account resolution matrix (explicit, implicit-one, zero, multiple, foreign, invalid),
  version conflict/`currentVersion` visibility, partial updates, deletion safeguards,
  sharing status/transitions/retries, search edge cases, share URL
  construction/`PublicBaseUrl` validation.
- Error envelopes, `content`/`structuredContent` parity, unknown-field rejection,
  `outputSchema` conformance for success results, and `ErrorEnvelope` shapes for errors;
  unexpected exception → `internal_error`; request cancellation propagates.
- Domain authorization stays in domain services; tool handlers map domain outcomes to MCP
  errors. Errors never leak inaccessible book existence or foreign account details.

### Domain tests

Add domain tests for every prerequisite change: list entry concurrency tag, account
ordering, access entry order/id/status data, transition retry loop, idempotent
request/withdraw races.

