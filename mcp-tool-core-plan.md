# MCP Tool Core & Handler Architecture Plan

Companion to `mcp-design-proposal.md`. This plan covers **how** the MCP surface is
structured: how `ToolsListHandler`/`ToolsCallHandler` become thin gateways, how the
four static gateway ("super") tools are packaged, how security/permissions are
shared, and how the 24 workflow ("delegated") tools plug in through registered
interfaces with clean, controller-like code.

This is intentionally written as three plan iterations. The first two are kept
short and record what was wrong with them; iteration 3 is the plan to implement.

---

## Iteration 1 — registry + handlers call tools directly

Initial shape:

- Four gateway tools live in a `McpGatewayTools` class and are hard-coded in
  `ToolsListHandler`/`ToolsCallHandler`.
- Each workflow tool implements `IMcpTool` with `Name`, `Scope`, raw
  `JsonElement InputSchema`, and `Task<object?> InvokeAsync(JsonElement args)`.
- `ToolsCallHandler` resolves the tool by name, checks the required scope,
  parses JSON, and dispatches. `ToolsListHandler` filters the catalog by scope
  itself.
- Tool classes manually read `JsonElement`, validate fields, map DAO results to
  anonymous/DTO objects, and return either a result or an error object.

Problems found:

- Scope checks exist in both handlers and in `invoke_tool`, so listing and
  calling can drift. Out-of-scope tools must be indistinguishable from unknown
  tools; hand-written checks make that easy to get wrong.
- Protocol errors and tool execution errors are mixed in the handler.
- Every tool re-implements JSON parsing, unknown-field rejection, account
  resolution, version conflict mapping, and error envelopes. This is the same
  "intense custom JSON insanity" as the MCP controller, just spread out.
- Schemas are hand-written strings that drift from the DTOs and from runtime
  validation.
- There is no clear boundary between transport, MCP capability security, account
  resolution, and domain authorization.
- DI lifetime is unresolved: tools depend on singleton domain services, but the
  catalog must not capture request-scoped state.
- Domain gaps (recipe list entries lack versions, access-entry transitions have
  no retry helper, access entries have no stable creation order) are discovered
  only when tools are written, not designed in.

Verdict: rejected. It works for four stub gateway tools and becomes
unmaintainable at 24 tools.

---

## Iteration 2 — typed `McpTool<TInput, TOutput>` base + one invoker

Refinements:

- Workflow tool authors subclass `McpTool<TInput, TOutput>` and implement only
  `HandleAsync(TInput input, McpToolExecutionContext ctx, CancellationToken ct)`.
- Attributes on the tool/input/output types describe name, scope, category,
  annotations, bounds, and descriptions.
- A shared `McpToolInvoker` validates/binds arguments, resolves accounts, invokes
  the tool, maps errors, and serializes `content`/`structuredContent`.
- `McpToolCatalog` is immutable and built from registered tool metadata; a
  `McpCallerContext` carries OIDC identity and granted scopes.
- `ToolsListHandler`/`ToolsCallHandler` delegate to an `IMcpToolSurface`.

Still not right:

- "Gateway" was not a real architectural concept. `ToolsListHandler` still knew
  about `ToolExposure` and gateway-vs-workflow descriptors, and `invoke_tool`
  duplicated dispatch/security logic with the call handler.
- Scope filtering was described as "in the catalog", but the handlers still
  needed the catalog for two different questions: what to advertise, and what
  may be invoked. Those must be one authority, not two methods that can diverge.
- `invoke_tool` is special: it returns the target result **unchanged** (no
  second wrapper or second `outputSchema` envelope). A generic `TOutput`
  pipeline would accidentally wrap it unless result pass-through is modeled
  explicitly.
- Schema generation from C# types alone was underspecified: optional vs
  required, `additionalProperties: false`, defaults, bounds, and the
  `anyOf [success, ErrorEnvelope]` output schema need explicit rules, and
  validation errors must have stable `{ path, message }` details instead of
  reflecting `JsonException` text.
- Conflict responses need `currentVersion` "when readable", which requires a
  deliberate post-conflict read policy; doing it generically risks leaking
  existence.
- The plan assumed tool classes could call current domain services directly.
  Several proposal outputs cannot be produced without domain additions (see
  "Domain prerequisites").
- Direct mode and gateway mode need distinct protocol behavior on unknown tool:
  direct `tools/call` is a JSON-RPC error; gateway `get_tool`/`invoke_tool` is a
  tool result with `isError: true` and `error.code = "unknown_tool"`.
- Existing handler tests construct `new ToolsListHandler()` and
  `new ToolsCallHandler()` with no dependencies; changing handler constructors
  is an expected, planned test update, not an accident.

Verdict: good tool-authoring ergonomics, but the surface/security boundary and
special gateway semantics need one more pass.

---

## Iteration 3 — final architecture

### 1. Core shape

```
McpController (unchanged transport)
  └─ ToolsListHandler / ToolsCallHandler   (thin JSON-RPC adapters only)
       └─ IMcpToolSurface                  (the core boundary)
            ├─ McpGatewayToolset           (static unit: 4 super tools)
            │    └─ McpToolCatalogAccess   (shared permission/visibility gate)
            ├─ McpToolInvoker              (single execution pipeline)
            │    ├─ McpToolCatalogAccess
            │    ├─ McpArgumentValidator / binder
            │    ├─ McpAccountResolver
            │    ├─ McpToolResultSerializer
            │    └─ registered IMcpTool implementations (24 workflow tools)
            └─ McpToolCatalogAccess        (direct mode list + call)
```

Rules:

- `ToolsListHandler` knows only how to turn `ListToolsResult` into a JSON-RPC
  response.
- `ToolsCallHandler` knows only how to parse the MCP `tools/call` params and
  distinguish protocol errors from tool results. It contains **no** tool names,
  scope checks, catalog logic, or account logic.
- `IMcpToolSurface` is the one entry point for both list and call, in both
  gateway and direct mode. This is what makes the handlers "gateways into the
  core".
- Security is enforced in the core (`McpToolCatalogAccess` +
  `McpToolInvoker`), not in handlers and not inside individual tools.
- Domain authorization remains in `IUsersService`, `IRecipeBooksService`,
  `IRecipesService`, and `ISearchIndexFacade`. MCP tools never inject
  `ApplicationDbContext` and never duplicate book/recipe permission checks
  beyond mapping domain results to MCP errors.

### 2. Caller context and the single permission gate

Add a small access-control helper in `Reciplex.Server.AccessControl` (or expose
read-only scope/credentials access alongside `HttpContextExtensions`) so MCP and
HTTP controllers use the same claim parsing:

```csharp
public sealed record McpCallerContext(
    string Authority,
    string Subject,
    IReadOnlySet<string> Scopes
);
```

- Built once per request from `HttpContext.User`: identity with `iss` + `sub`,
  `scope` claims (the same normalized claim type `Scopes.ClaimType`).
- `McpCallerContextFactory` lives in the MCP assembly (or AccessControl if it
  should be shared) and does not store `HttpContext`.
- Missing credentials: `[Authorize]` remains the outer gate; if the core is
  still handed no credentials, it returns a protocol/internal failure rather
  than pretending to be an account-less caller.

`McpToolCatalogAccess` is the **only** place that answers permission questions.
It wraps the immutable workflow catalog and a caller:

```csharp
IReadOnlyList<McpToolDescriptor> VisibleTools(McpCallerContext caller);
bool TryResolveVisible(McpCallerContext caller, string name, out McpToolDescriptor descriptor);
IReadOnlyList<string> SuggestVisible(McpCallerContext caller, string unknownName);
IReadOnlyList<McpToolDescriptor> VisibleInCategory(McpCallerContext caller, string? category);
```

- Required scope is a property of the descriptor; `Visible*` filters with
  `caller.Scopes.Contains(descriptor.RequiredScope)`.
- Out-of-scope and nonexistent names both return `false`; suggestions are drawn
  only from `VisibleTools(caller)`.
- `ToolsListHandler` in direct mode, `search_tools`, `list_tools`, `get_tool`,
  `invoke_tool`, and direct `ToolsCallHandler` all go through this one type.
- Gateway tool descriptors themselves require no workflow scope; listing them
  only requires an authenticated MCP session.

This directly addresses the "shared between call handler and list handler"
requirement: there is one permission decision, used by both.

### 3. Tool descriptors, registration, and clean tool classes

#### Descriptor

`McpToolDescriptor` is immutable metadata:

```csharp
public sealed record McpToolDescriptor(
    string Name,                     // snake_case, validated at startup
    string Title,
    string Description,
    string Category,                 // accounts|books|recipes|discovery|sharing
    string Summary,                  // one-line, for discovery
    IReadOnlyList<string> Keywords,
    string RequiredScope,
    JsonObject InputSchema,
    JsonObject OutputSchema,
    McpToolAnnotations Annotations
);
```

Workflow descriptors are built from the tool class/DTO metadata at startup and
stored in a `FrozenDictionary<string, McpToolDescriptor>`. Startup validates:

- MCP name characters and uniqueness; no workflow tool may use a gateway name.
- Category is one of the five catalog categories.
- Required scope is a known `Scopes` constant.
- Input schema is an object schema with `additionalProperties: false`.
- Output schema is `anyOf [success, ErrorEnvelope]` (except pass-through
  semantics documented for `invoke_tool`).
- Every registered tool has a descriptor and every descriptor has a resolvable
  tool registration.

#### Tool authoring interface

Keep a non-generic interface for DI/catalog registration and a generic base class
that removes all JSON/serialization noise:

```csharp
public interface IMcpTool
{
    McpToolDescriptor Descriptor { get; }
    Task<McpToolCallResult> InvokeAsync(
        McpToolInvocation invocation,
        CancellationToken ct);
}

public abstract class McpTool<TInput, TOutput> : IMcpTool
    where TInput : class
{
    protected abstract Task<McpToolOutcome<TOutput>> HandleAsync(
        TInput input,
        McpToolExecutionContext context,
        CancellationToken ct);
}
```

- `McpToolInvocation` is the framework-owned raw invocation (caller, raw
  arguments, resolved account, services needed by the base).
- `McpTool` base implementation: validate raw arguments against `InputSchema`,
  deserialize `TInput`, call `HandleAsync`, then hand the typed outcome to
  `McpToolResultSerializer` to produce `McpToolCallResult`.
- `McpToolOutcome<TOutput>` represents success or a stable `McpToolError`. Tools
  return errors as values, not exceptions. Unexpected exceptions are caught by
  the invoker and become `internal_error`; cancellation is rethrown.
- `McpToolExecutionContext` carries `McpCallerContext`, the resolved `Account`
  (`AccountKey`, `UserId`, `DisplayName`, `Version` when applicable) for
  account-scoped tools, and the request `CancellationToken` is passed
  separately. Tools do not see `HttpContext` or `JsonElement`.
- Tool classes inject domain services through constructors, exactly like an
  ASP.NET controller injects services. Request/response records live next to
  the tool (or in a shared `Contracts` namespace) and play the role of
  controller request/response models.

Example of the intended shape:

```csharp
[McpTool(
    "list_books",
    Category = McpToolCategories.Books,
    Scope = Scopes.BooksRead,
    RequiredAccount = true,
    ReadOnly = true,
    Idempotent = true)]
public sealed class ListBooksTool(
    IRecipeBooksService recipeBooks,
    IStringIdProvider ids
) : McpTool<ListBooksInput, Page<BookResponse>>
{
    protected override async Task<McpToolOutcome<Page<BookResponse>>> HandleAsync(
        ListBooksInput input,
        McpToolExecutionContext context,
        CancellationToken ct)
    {
        var result = await recipeBooks.ListRecipeBooksAsync(
            context.Account!.UserId,
            new ListRecipeBooksArgs { ... },
            ct);
        // map success/validation result; no JSON, no scope check, no account lookup
    }
}
```

Layout mirrors controllers: `Tools/Accounts`, `Tools/Books`, `Tools/Recipes`,
`Tools/Discovery`, `Tools/Sharing`, one tool class per workflow tool. The tool
class is analogous to a controller action; the base class + invoker are the
MCP equivalent of model binding, filters, authorization, and `ObjectResult`
formatting; `McpToolExecutionContext` is the minimal replacement for
`HttpContext`/controller state.

#### Registration

- `services.AddMcpTool<TTool>()` registers the descriptor metadata (singleton)
  and the tool implementation (scoped or singleton only if it injects no scoped
  services; default scoped to stay compatible with future dependencies).
- `services.AddMcpToolsFromAssembly(typeof(SomeTool).Assembly)` scans for
  concrete `IMcpTool` implementations and registers them. The registration is
  explicit enough for tests (register selected tools/fakes) while keeping the
  composition root small.
- The catalog is a singleton built from all `McpToolRegistration` entries. It
  stores descriptors/factories, not captured tool instances with request state.
  The invoker resolves the `IMcpTool` from the current request scope per call.
- Gateway tools are **not** registered as workflow tools. They are part of one
  built-in `McpGatewayToolset` (descriptors + operations), so they cannot be
  discovered, shadowed, or invoked through the workflow catalog.

### 4. Super tools as one static unit

`McpGatewayToolset` owns all four gateway descriptors and their operations. It is
a singleton (only depends on core services), with no per-request mutable state.

```csharp
public interface IMcpGatewayToolset
{
    IReadOnlyList<McpToolDescriptor> Descriptors { get; }
    Task<McpToolCallResult> SearchToolsAsync(McpCallerContext caller, JsonElement arguments, CancellationToken ct);
    Task<McpToolCallResult> ListToolsAsync(McpCallerContext caller, JsonElement arguments, CancellationToken ct);
    Task<McpToolCallResult> GetToolAsync(McpCallerContext caller, JsonElement arguments, CancellationToken ct);
    Task<McpToolCallResult> InvokeToolAsync(McpCallerContext caller, JsonElement arguments, CancellationToken ct);
}
```

- `search_tools`, `list_tools`, `get_tool` use `McpToolCatalogAccess` (permitted
  views only), `McpCursorCodec` (for `list_tools`), and the shared result
  serializer. They never load full schemas into search/list responses.
- `invoke_tool` validates the outer `{ name, arguments }` shape, resolves the
  target through `McpToolCatalogAccess` (so out-of-scope is `unknown_tool` with
  permitted suggestions), then calls the same `McpToolInvoker` used by direct
  mode. Its handler returns the target `McpToolCallResult` **as-is**; it does
  not wrap it or re-run the gateway output schema.
- Gateway `search_tools`/`list_tools`/`get_tool` errors such as
  `validation_error`/`unknown_tool` are tool results (`isError: true`), not
  JSON-RPC errors. Gateway invocation itself is one of the four advertised
  tools; calling an unknown top-level gateway name is a protocol error.

### 5. Surface and protocol boundary

`IMcpToolSurface`:

```csharp
public interface IMcpToolSurface
{
    Task<IReadOnlyList<McpToolDescriptor>> ListAdvertisedToolsAsync(
        McpCallerContext caller, CancellationToken ct);
    Task<McpToolSurfaceCallResult> CallAsync(
        McpCallerContext caller, string name, JsonElement arguments, CancellationToken ct);
}
```

`ListAdvertisedToolsAsync` reads `Reciplex:Mcp:ToolExposure`:

- `gateway` (default): the four gateway descriptors.
- `direct`: `McpToolCatalogAccess.VisibleTools(caller)` workflow descriptors.

`CallAsync`:

- `gateway`: name must match one of the four gateway names; dispatch inside
  `McpGatewayToolset`.
- `direct`: resolve via `McpToolCatalogAccess.TryResolveVisible`; if not visible,
  return a **protocol unknown-tool** marker (the handler turns it into
  `-32602 InvalidParams, "Unknown tool: <name>"` matching today's behavior);
  otherwise invoke through `McpToolInvoker`.

`ToolsListHandler` becomes:

1. Build `McpCallerContext` from `HttpContext`.
2. `surface.ListAdvertisedToolsAsync(...)`.
3. Return `JsonRpcResultResponse(request.Id, new ListToolsResult { Tools = descriptors })`.

`ToolsCallHandler` becomes:

1. Validate `params.name` is a non-empty string; validate `params.arguments`
   when present is an object (missing means `{}`), else JSON-RPC
   `InvalidParams`. Malformed outer params are protocol errors.
2. Build caller context and call `surface.CallAsync(...)`.
3. If protocol-unknown tool, return `JsonRpcErrorResponse(Id, -32602,
   "Unknown tool: " + name)`. Existing `McpController` tests keep covering this
   behavior with a fake surface.
4. Otherwise return `JsonRpcResultResponse(request.Id, callResult)`.

`ListToolsResult.Tools` becomes a typed list of tool definition/DTO objects
(`name`, `title`, `description`, `inputSchema`, `outputSchema`, `annotations`)
rather than `IReadOnlyList<object>`.

### 6. Execution pipeline (`McpToolInvoker`)

Every workflow tool invocation — direct `tools/call` or gateway `invoke_tool` —
runs the exact same pipeline:

1. **Resolve permission.** `McpToolCatalogAccess.TryResolveVisible(caller, name)`.
   Failure => `unknown_tool` tool result with permitted-name suggestions (gateway
   surface); direct mode converts to protocol error at the handler boundary.
2. **Validate outer arguments.** Must be a JSON object; validate against the
   descriptor's `inputSchema` before deserialization. Unknown fields fail with
   `validation_error` details `{ issues: [{ path, message }] }`. Do not rely on
   exception text from System.Text.Json.
3. **Bind typed input.** Deserialize validated JSON into `TInput` using shared
   web JSON options; a binding failure is still `validation_error`, never an
   unhandled exception.
4. **Resolve account (if `RequiredAccount`).**
   - `account` is an ordinary optional string field in the schema, excluded only
     for `list_my_accounts` and `create_account`.
   - Explicit key: decode with `IStringIdProvider`; lookup in the caller's
     `GetUsersBySubjectAsync(authority, subject)` set. Missing/foreign/invalid
     all return `not_found` without revealing existence.
   - Omitted, one account: use it.
   - Omitted, zero accounts: `account_required` with
     `details.suggestedTool = "create_account"`.
   - Omitted, multiple accounts: `account_ambiguous` with only the caller's
     `{ accountKey, displayName }` summaries.
   - Never trust a client-supplied `accountKey` without membership check.
5. **Invoke tool.** Resolve scoped `IMcpTool`, call its base `InvokeAsync` with
   the typed input/context. Catch unexpected exceptions => log and return
   `internal_error` tool result; rethrow `OperationCanceledException` when the
   request token is cancelled.
6. **Serialize once.** `McpToolResultSerializer` takes the typed outcome,
   produces `structuredContent` (success payload or `ErrorEnvelope`), validates
   it against the descriptor's output schema (including the error branch), and
   produces `content = [{ type: "text", text = compact JSON of the same object }]`.
   Text and structured data come from one serialization, so they cannot drift.

`invoke_tool` pass-through is explicit: the gateway's `InvokeToolAsync` calls the
invoker and returns its `McpToolCallResult` directly. All other tools flow
through the serializer for their own descriptor.

### 7. Shared tool-authoring helpers

Keep these in the core so no tool re-implements them:

- **Result/error conventions.**
  - `McpToolError` factories for stable codes: `validation_error`, `not_found`,
    `forbidden`, `insufficient_scope`, `account_required`,
    `account_ambiguous`, `version_conflict`, `search_unavailable`,
    `unknown_tool`, `rate_limited`, `internal_error`.
  - `McpDomainResultMapper` (or extension methods per domain) maps
    `DatabaseResultVariant` results to outcomes, with one consistent switch per
    domain result family instead of ad-hoc switches in every tool.
  - `version_conflict` helper: after a domain `ConflictResult`, re-read the
    resource only if the caller can read it and include
    `details.currentVersion`; otherwise omit it. Never include a foreign
    resource's version. Conflict details include `{ resource, key, currentVersion? }`.
  - Duplicate-create/delete wording is centralized (`DeletionQueuedResult`
    warning text).
- **Partial updates.** Update tools read the current record, check the observed
  version, merge only supplied fields, and write with the same version so the
  domain layer still rejects races. DTOs use nullable optional fields plus a
  schema that rejects explicit `null`; "all optional fields omitted" is a
  `validation_error`. Name fields reject `""`; description/details permit `""`.
- **Cursors.** `McpCursorCodec` uses ASP.NET Core Data Protection with a fixed
  purpose string. Payload contains version, tool name, caller binding
  (authority/subject hash or equivalent), account id, filter/query/limit
  fingerprint, and pagination state. Authenticated/encrypted so tampering and
  foreign callers fail. Reusing with different params returns `validation_error`.
  List tools use after-id/last-name style state; search encodes offset (offset is
  internal state, never an input).
- **Pagination.** `McpPagination` fetches `limit + 1` where the domain service
  supports `ResultCount`, trims the extra row, and sets `nextCursor` only when
  more rows exist. Validate the service accepts the extra count without
  violating any domain cap (the tools cap limit at 100; the domain service's
  `Take` has no lower cap). Search follows the existing search controller's
  next-offset rule, represented as an opaque cursor.
- **Share URLs.** `McpPublicUrlBuilder` validates
  `Reciplex:Mcp:PublicBaseUrl` as an absolute `http`/`https` URL at startup when
  MCP is enabled, normalizes trailing slashes, and builds
  `{base}/books/{bookKey}/invitation/{shareKey}` using URL-encoded path
  segments. `Book.sharing.shareUrl` is emitted only when sharing is enabled and
  the caller has `mayShare`; raw share keys are never a separate MCP field.
- **Access-entry transitions.** The bounded read-modify-write retry loop belongs
  in the Database domain layer (see prerequisites), not in MCP tools. The tools
  call explicit domain transition methods and never expose an entry version.
- **Access-entry status mapping.** One mapper from
  `(Reviewed, MayViewBook, MayEditBook)` to `pending | approved | denied` and
  `mayEdit` (only meaningful/true for approved entries), used by all sharing
  tools.

### 8. Schema and validation strategy

To keep tool code clean and avoid schema drift:

- DTO records + a small set of MCP schema attributes (name, description, bounds,
  defaults, enum, keywords) are the single source of truth for input schemas.
  The schema builder emits JSON Schema 2020-12 with:
  - object types, camelCase properties, `required` for required fields,
    `additionalProperties: false`;
  - string/integer bounds, enums, defaults, and field descriptions;
  - nullable/optional fields represented as optional (never `null` unless
    explicitly intended; the current design uses omission, not null).
- Output schemas are built from typed output records and wrapped automatically as
  `anyOf: [successShape, ErrorEnvelope]`. Shared shapes (`Page<T>`,
  `AccountSummary`, `Book`, `RecipeSummary`, `RecipeView`, `AccessEntry`,
  `AccessStatusView`, `SearchResultItem`, `DeletionQueuedResult`,
  `ToolSummary`, `ErrorEnvelope`) live in one schema/DTO module.
- A small internal `McpJsonSchemaValidator` validates raw arguments against the
  generated input schema before binding, producing stable `{ path, message }`
  issues. It only needs the JSON Schema subset emitted by the builder. Unit tests
  cover unknown fields, missing fields, wrong types, bounds, enums, arrays, and
  nested objects. If the subset grows beyond what is safe to maintain, swap the
  validator implementation behind the same interface; tools and descriptors do
  not change.
- The gateway tool schemas are static and hand-specified (they are fixed MCP
  contracts), but still validated/serialized through the same schema and result
  serializer so their errors and text blocks follow the same rules.

### 9. Exposure options and Host wiring

Move MCP options into `Reciplex.Server.Mcp` (Host binds them) or bind the
existing Host `ReciplexMcpServerOptions` into an MCP-owned options record so the
MCP assembly does not depend on Host:

- Section `Reciplex:Mcp`:
  - `Enabled` (existing intent; Host decides endpoint wiring),
  - `Audience` (existing),
  - `ToolExposure`: `Gateway` (default) | `Direct`,
  - `PublicBaseUrl`: validated absolute `http`/`https` URL when enabled.
- `AddReciplexMcp(...)` registers options + validators, `McpCallerContextFactory`,
  catalog/registration, access policy, cursor codec, gateway toolset, invoker,
  serializer, `IMcpToolSurface`, and the command handlers. Host replaces the
  direct `AddMcpCommandHandlers()` call with this composition method.
- Keep `McpController` and its filters untouched. It is transport code; only the
  two tool handlers change to depend on `IMcpToolSurface`.
- Note existing gap: `McpController` is currently mapped under
  `MapGroup("/api/v1")` (so `/api/v1/mcp`), and `ReciplexMcpServerOptions` is not
  wired to DI. Endpoint path/gating is a Host integration follow-up, not part of
  the core rewrite, and should be decided before enabling production MCP.

---

## Workflow tool catalog and domain dependencies

All 24 workflow tools use `McpCallerContext` + account resolution from the core.
Scope mapping is exactly as in `mcp-design-proposal.md`:

| Category | Tool | Scope | Primary domain call(s) |
| --- | --- | --- | --- |
| accounts | `list_my_accounts` | `users:read` | `IUsersService.GetUsersBySubjectAsync` |
| accounts | `create_account` | `users:write` | `IUsersService.CreateUserAsync` |
| accounts | `update_account` | `users:write` | `GetUserAsync` + `UpdateUserAsync` |
| accounts | `delete_account` | `users:write` | `QueueUserDeleteAsync` |
| books | `list_books` | `books:read` | `IRecipeBooksService.ListRecipeBooksAsync` |
| books | `get_book` | `books:read` | `GetRecipeBookAsync` |
| books | `create_book` | `books:write` | `CreateRecipeBookAsync` |
| books | `update_book` | `books:write` | `GetRecipeBookAsync` + `UpdateRecipeBookAsync` |
| books | `delete_book` | `books:write` | `QueueRecipeBookDeleteAsync` |
| books | `rotate_book_share_link` | `books:write` | `UpdateShareKeyAsync(Regenerate)` |
| books | `disable_book_share_link` | `books:write` | `UpdateShareKeyAsync(Clear)` |
| recipes | `list_recipes` | `books:read` | `ListRecipesAsync` |
| recipes | `get_recipe` | `books:read` | `GetRecipeAsync` |
| recipes | `create_recipe` | `books:write` | `CreateRecipeAsync` |
| recipes | `update_recipe` | `books:write` | `GetRecipeAsync` + `UpdateRecipeAsync` |
| recipes | `delete_recipe` | `books:write` | `QueueRecipeDeleteAsync` |
| discovery | `search_library` | `books:read` | `ISearchIndexFacade.SearchAsync` |
| sharing | `check_book_access` | `share-requests:read` | access status query + entry data |
| sharing | `request_book_access` | `share-requests:write` | `RequestShareAccessAsync` + idempotent retry |
| sharing | `withdraw_book_access` | `share-requests:write` | `WithdrawShareAccessAsync` + retry |
| sharing | `list_book_access` | `books:write` | access-entry list/search |
| sharing | `approve_book_access` | `books:write` | access-entry transition method |
| sharing | `deny_book_access` | `books:write` | access-entry transition method |
| sharing | `revoke_book_access` | `books:write` | access-entry transition method |

### Domain prerequisites (do these before/with the relevant tool phase)

These are gaps in `Reciplex.Server.Database` relative to the proposal's output
contracts. Fixing them in the domain layer keeps MCP tools clean and testable.

1. **Recipe list versions.** `RecipeListEntryDao` has no `ConcurrencyTag`, but
   `RecipeSummary` requires `version`. Add the concurrency tag to the list entry
   projection/DAO (and the query) or add a dedicated list projection for MCP.
2. **Account ordering.** `GetUsersBySubjectAsync` returns an unordered list;
   `list_my_accounts` promises stable creation order. Add `OrderBy(u => u.Id)`.
3. **Access-entry listing.** `ListUsersWithShareAccess` returns an unordered
   list without entry id/creation timestamp, and `RecipeBookUserPermissionsDao`
   has no entry identity. Add entry id/created data and deterministic creation
   order (or a bounded list/paging method) so `list_book_access` can filter by
   status, paginate, and map `collaboratorKey`.
4. **Access-entry status data.** `RecipeBookAccessRequestStatus` does not carry
   `MayEditBook`, which `check_book_access` needs when approved. Extend the
   status result (or add a focused query) so tools can return `mayEdit` without
   a second raw-DB query. Keep existing HTTP response mapping unchanged.
5. **Access-entry transitions with retry.** Add explicit domain methods for
   approve/deny/revoke (and retry handling for request/withdraw unique/delete
   races) that:
   - verify the caller's `mayManageAccess` via domain permissions,
   - perform a bounded read-modify-write retry loop over the entry concurrency
     tag,
   - never set `Reviewed` back to false,
   - return the updated entry DAO (for approve/deny) or a revoked marker,
   - return `not_found` if the entry disappears during the race,
   - reject owners/unknown targets as `not_found`,
   - leave `UpdateUsersShareAccessAsync` behavior for the HTTP controller
     unchanged unless shared internals are safe.
6. **Idempotent request/withdraw races.** `RequestShareAccessAsync` can return
   `ConflictResult` on a concurrent duplicate; per the proposal, retry internally
   and return the existing entry. `WithdrawShareAccessAsync` retries internally;
   if the entry disappears, return `not_found`.
7. **Search result mapping.** `SearchIndexAsyncArgs` has no offset upper bound
   validation in the domain validator; the tool validates query/filter/limits
   and wraps offset in a cursor. Confirm `BookNotFoundResult` covers inaccessible
   book filters without leaking which key failed. Map hits to unified items using
   the returned history/lookup lists while preserving relevance order.
8. **Book/recipe deletion/version mapping.** No new domain method is required
   if tools use existing queue methods with concurrency tags, but conflict
   current-version re-reads must use the domain's read methods so inaccessible
   resources stay `not_found`.

---

## Implementation phases

Each phase is a vertical slice that adds registrations; it must not require
changes to the gateway core or handlers after Phase 1.

### Phase 0 — Harness and contracts
- Add test fakes/builders for `McpCallerContext`, fake domain services,
  ephemeral data protection for cursors, and an in-memory surface harness.
- Add schema/validation/result-serializer tests first (unknown fields, bounds,
  text/structured parity, error branch, output schema conformance).
- Decide/record the small remaining contracts: direct-mode unknown tool uses
  existing `-32602 InvalidParams` message; tool classes are one-per-tool and
  scoped; gateway descriptors are static.

### Phase 1 — Core + super tools (no workflow catalog yet)
- Add caller context, catalog/registration scaffolding, `McpToolCatalogAccess`,
  invoker pipeline, account resolver, result serializer, cursor codec,
  `McpGatewayToolset`, `IMcpToolSurface`, and options binding/validation.
- Wire `ToolsListHandler`/`ToolsCallHandler` to `IMcpToolSurface`; update
  controller/handler tests to inject surface fakes.
- Implement `search_tools`, `list_tools`, `get_tool`, `invoke_tool` over an
  empty/partially populated test catalog.
- Acceptance: gateway `tools/list` returns exactly the four super tools; scope
  filtering hides out-of-scope catalog entries; out-of-scope names are
  indistinguishable from nonexistent names; gateway errors are tool results;
  direct-mode unknown calls are protocol errors; `invoke_tool` returns target
  result unchanged.

### Phase 2 — Read/discovery tools
- Implement `list_my_accounts`, `list_books`, `get_book`, `list_recipes`,
  `get_recipe`, `search_library`.
- Apply domain prerequisites 1, 2, 7 (and any read-only status data needed
  later); implement cursor/pagination helpers and unified search mapping.
- Acceptance: read-only annotations, account implicit/explicit matrix,
  version fields, stable ordering, cursor binding/tamper tests, search disabled
  and book-filter errors, no schema payloads in discovery results.

### Phase 3 — Book/recipe mutations
- Implement `create_book`, `update_book`, `delete_book`,
  `rotate_book_share_link`, `disable_book_share_link`, `create_recipe`,
  `update_recipe`, `delete_recipe`.
- Add partial-merge helper behavior, conflict/currentVersion mapping, share URL
  builder, deletion queued results.
- Acceptance: read-only/forbidden/not-found separation, partial updates preserve
  omitted fields and reject all-omitted, stale version conflicts include current
  version only when readable, share URL encoding and permission gating, queued
  deletion hides immediately.

### Phase 4 — Sharing workflows
- Apply domain prerequisites 3–6 (entry listing/order/data, transition retry
  loop, idempotent request/withdraw).
- Implement `check_book_access`, `request_book_access`, `withdraw_book_access`,
  `list_book_access`, `approve_book_access`, `deny_book_access`,
  `revoke_book_access`.
- Acceptance: status derivation, one-way `Reviewed`, owner rejection,
  denied-entry behavior, bounded retry with disappearing entry => `not_found`,
  no entry version in MCP input/output, collaborator key mapping, status
  filtering and pagination.

### Phase 5 — Account mutations, direct mode, polish
- Implement `create_account`, `update_account`, `delete_account`
  (`confirm: true` enforcement).
- Complete direct exposure mode tests, annotation completeness, error table
  tests, end-to-end workflow test, docs/workflow examples, and Host option
  validation (`PublicBaseUrl`, `ToolExposure`).
- Acceptance: all 24 catalog tools have valid descriptors/schemas/annotations;
  `invoke_tool` and direct invocation share authorization/validation/error
  behavior; full create → update → conflict → search → share → approve → revoke
  workflow passes.

---

## Guardrail tests / definition of done

- **Architecture guards**
  - All registered tool names are unique, valid MCP names, snake_case, not
    gateway names, and singletons in the catalog.
  - Every workflow descriptor has a known scope, valid category, input schema
    with `additionalProperties: false`, and output schema with the error branch.
  - Tool classes inject only domain services/framework abstractions — no
    `ApplicationDbContext`, `HttpContext`, or raw `JsonElement` in
    `HandleAsync` signatures. `McpToolInvoker` and the gateway toolset are the
    only places that see raw JSON.
  - List and call use the same permission gate: table-driven parity tests for
    every scope combination.
- **Behavioral tests**
  - Default gateway `tools/list` = four tools; direct mode = permitted workflow
    tools only; scope filtering at discovery and invocation; out-of-scope =
    nonexistent.
  - `search_tools` overview vs matches, deterministic ranking, no schemas;
    `list_tools` pagination/cursor binding; `get_tool` schema loading;
    `invoke_tool` result pass-through and parity with direct mode.
  - Account resolution matrix (explicit, implicit-one, zero, multiple, foreign,
    invalid), version conflict/currentVersion visibility, partial updates,
    deletion safeguards, sharing status/transitions/retries, search edge cases,
    share URL construction/`PublicBaseUrl` validation.
  - `structuredContent`/text block parity and output-schema validation for both
    success and error results; unexpected exception => `internal_error`; request
    cancellation propagates.
- **Domain tests** for every prerequisite change: list entry concurrency tag,
  account ordering, access entry order/id/status data, transition retry loop,
  idempotent request/withdraw races.

Anti-goals: no raw JSON plumbing in tool classes; no scope checks inside tool
handlers; no `invoke_tool` result re-wrapping; no schema duplication between
hand-written JSON strings and DTOs; no raw `ApplicationDbContext` access from
MCP; no exposing foreign accounts or inaccessible book existence through errors
or conflicts.
