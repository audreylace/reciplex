# Reciplex MCP API — Plan v2 (Official .NET MCP SDK)

## Recommendation

Use the official MCP C# SDK (`ModelContextProtocol` + `ModelContextProtocol.AspNetCore`,
maintained by the Microsoft/Anthropic MCP project) instead of maintaining our own
JSON-RPC, Streamable HTTP, tool registry, schema generator, argument binder, result
serializer, and filter pipeline.

Keep the **product contract** from `mcp-design-proposal.md` (workflow-shaped tools,
progressive disclosure, scope-based visibility, versions, error shapes, sharing rules).
Drop the **framework rewrite** described in `mcp-tool-core-plan.md` (custom `McpController`,
`IMcpCommandHandler`, `IMcpTool`, generic tool base, `McpToolInvoker`, schema builder,
JSON Schema validator, result serializer, and custom JSON-RPC DTOs).

The middle path is deliberately small: the SDK owns protocol and tool mechanics; we add
only the policy hooks the SDK does not know about:

1. Reciplex tool metadata (`category`, `summary`, `keywords`) and a declarative
   `[RequireMcpScope(...)]` attribute carrying the scopes a tool accepts.
2. Progressive disclosure (`gateway` vs `direct` advertised tool surface).
3. Scope visibility (evaluated from the same `[RequireMcpScope]` requirements for discovery
   and invocation, while keeping out-of-scope indistinguishable from unknown).
4. Domain helpers that are genuinely Reciplex-specific (account resolution, domain result
   mapping, cursors, partial updates, share URLs, access-entry transitions).

The existing `src/Reciplex.Server.Mcp` protocol layer is replaced, not extended.

---

## Why the SDK fits

The initial objection was that the SDK's attribute-based tools were static, while we need
a dynamic surface. In practice the SDK exposes the right extension points:

- Tools are ordinary `McpServerTool` instances. They can be registered from methods,
  created with `McpServerTool.Create`, or derived from `McpServerTool` /
  `DelegatingMcpServerTool`.
- `McpServerOptions.ToolCollection` is mutable per request via
  `HttpServerTransportOptions.ConfigureSessionOptions`. In stateless mode that callback
  runs for every HTTP request with the current `HttpContext`, so we can choose the
  advertised tool set from the authenticated caller.
- Request filters (`AddListToolsFilter`, `AddCallToolFilter`) wrap the SDK's tool handlers.
  They are the enforcement hook for visibility and call-time checks.
- Tool methods receive `ClaimsPrincipal`, `CancellationToken`, `McpServer`, and DI services
  without exposing those parameters in the input schema.
- The SDK generates input schemas from method/DTO types, binds arguments, emits
  `content`/`structuredContent`, handles `CallToolResult`/`IsError`, maps unexpected
  exceptions, propagates cancellation, and implements the 2026-07-28 stateless protocol
  (including `server/discover`, optional `initialize`, per-request metadata, MCP headers,
  and `notifications/cancelled`).

SDK packages to use (pin in `Directory.Packages.props`, verify latest 2.x at implementation
time; `2.5.0` was current when this plan was written and supports `net11.0`):

- `ModelContextProtocol` (Core + hosting/DI/tooling)
- `ModelContextProtocol.AspNetCore` (Streamable HTTP endpoint, `MapMcp`,
  `AddAuthorizationFilters`)

---

## Ownership boundary

| Concern | Owner |
| --- | --- |
| JSON-RPC 2.0 envelope, protocol version negotiation, 2026-07-28 metadata/headers | SDK |
| Streamable HTTP transport, stateless request handling, content negotiation, cancellation | SDK |
| `server/discover`, `tools/list`, `tools/call`, protocol error codes | SDK |
| Tool registration, input/output schema generation, argument binding, JSON conversion | SDK |
| `content` text block + `structuredContent` generation, `CallToolResult` / `IsError` | SDK |
| DI scopes, `ClaimsPrincipal` injection, request cancellation | SDK |
| Tool metadata: category, summary, keywords | Reciplex `[McpToolMetadata]` |
| Declarative per-tool scope authorization (`[RequireMcpScope]`) | Reciplex attribute + ASP.NET Core authorization filters |
| Progressive disclosure / gateway exposure | Reciplex filter + gateway tools |
| Visibility filtering and out-of-scope = unknown semantics | Reciplex `McpToolCatalogAccess` |
| Account resolution, versions, cursors, partial updates, domain error mapping | Reciplex helpers |
| Domain authorization and persistence | Existing domain services |

Do **not** build a wrapper around the SDK's tool pipeline. Tool methods are ordinary
methods registered with the SDK; there is no `McpTool<TInput, TOutput>` base class and no
custom schema/binder/serializer.

---

## Target architecture

```
ASP.NET Core pipeline
  auth / rate limiting / host + origin policy
    └─ app.MapMcp("/api/v1/mcp").RequireAuthorization()   [SDK ASP.NET Core transport]
         └─ McpServer                                      [SDK]
              ├─ AddAuthorizationFilters                    [SDK]
              │    └─ [RequireMcpScope(...)] attrs          [Reciplex attributes]
              ├─ ConfigureSessionOptions (per request)     [Reciplex hook]
              │    - builds McpCallerContext
              │    - sets advertised ToolCollection:
              │        gateway => 4 gateway tools
              │        direct  => scope-visible workflow tools
              ├─ ListToolsFilter / CallToolFilter           [Reciplex exception/guard hook]
              └─ SDK dispatch
                   ├─ gateway tools (search/list/get/invoke)
                   └─ workflow tools (24 SDK tools)
                        ├─ domain services
                        └─ Reciplex helpers

Reciplex.Server.Mcp (our code)
  WorkflowToolCatalog          SDK McpServerTool instances + metadata + parsed scope requirements
  McpGatewayToolset            search_tools, list_tools, get_tool, invoke_tool
  McpToolCatalogAccess         single visibility authority (uses same auth requirements)
  McpCallerContextFactory      HTTP claims -> caller context
  McpToolExecutionGuard        shared guard used by call filter + invoke_tool
  RequireMcpScopeAttribute     [RequireMcpScope] + McpScopeRequirement / handler
  Domain helpers               accounts, cursors, partial merge, errors, share URLs
```

---

## What gets deleted from `src/Reciplex.Server.Mcp`

Delete the hand-rolled protocol implementation instead of porting it:

- `Controllers/McpController.cs`
- `Filters/McpAcceptHeaderFilter*`, `McpJsonContentTypeFilter*`, `McpExceptionFilter*`
  (SDK HTTP transport handles these), and `McpOriginFilter*` (replaced by endpoint-level
  origin/CORS/host policy below)
- `Handlers/IMcpCommandHandler.cs`, `ServerDiscoverHandler.cs`, `ToolsListHandler.cs`,
  `ToolsCallHandler.cs`
- `Models/*` JSON-RPC/MCP transport DTOs (`JsonRpc*`, `ListToolsResult`, `DiscoverResult`,
  `RequestMetadata`, protocol capability records, etc.)
- `McpProtocol.cs`, `McpMethods.cs`, `McpErrorCodes.cs`
- `HttpRequestExtensions.cs`, `StringValuesExtensions.cs` if only used by the old
  controller/filters
- `ServiceCollectionExtensions.AddMcpCommandHandlers` and the `AddApplicationPart`
  registration for `Reciplex.Server.Mcp`

Do **not** port these concepts from `mcp-tool-core-plan.md`:

- `IMcpCommandHandler`, `IMcpTool`, `McpTool<TInput, TOutput>`
- `McpToolInvoker` binding/validation/serialization pipeline
- `McpToolDescriptor` schema builder and `McpJsonSchemaValidator`
- `McpToolResultSerializer`
- custom schema DTO generator or manual JSON Schema strings for workflow tools

Keep/reuse from the existing plans:

- All product semantics in `mcp-design-proposal.md` (24 tools, scopes, versions, pagination,
  errors, account rules, sharing workflow, annotations, gateway semantics).
- The useful Reciplex helpers and domain prerequisites listed in `mcp-tool-core-plan.md`
  (account resolution, cursor codec, partial-update merge, conflict `currentVersion`
  policy, `McpPublicUrlBuilder`, deletion-queued result, access-entry retry transitions,
  domain ordering/version/listing prerequisites).

---

## Host and endpoint wiring

In `Reciplex.Server.Mcp`:

```csharp
services
    .AddMcpServer()
    .WithHttpTransport(options =>
    {
        // 2026-07-28 is stateless-only; explicit for forward compatibility.
        options.Stateless = true;
        options.ConfigureSessionOptions = ConfigureMcpSession;
    })
    .WithTools(workflowTools)          // SDK McpServerTool instances
    .WithTools(gatewayTools)           // 4 SDK tools
    .AddAuthorizationFilters()         // honors [RequireMcpScope] / [Authorize] on tools
    .WithRequestFilters(filters =>
    {
        filters.AddListToolsFilter(McpFilters.ListVisibleTools);
        filters.AddCallToolFilter(McpFilters.MapToolErrors);
    });
```

`ConfigureMcpSession` runs per HTTP request in stateless mode. It reads the authenticated
principal/scopes from `HttpContext` and replaces `McpServerOptions.ToolCollection` with
the caller's advertised set for the configured `ToolExposure`.

Register the custom authorization handler alongside the server:

```csharp
services.AddAuthorization();
services.AddSingleton<IAuthorizationHandler, McpScopeAuthorizationHandler>();
```

In `Reciplex.Server.Host`:

- Bind `Reciplex:Mcp` options owned by the MCP assembly:
  - `Enabled` (gates endpoint registration)
  - `Audience` (existing OIDC/JWT audience)
  - `ToolExposure`: `gateway` (default) | `direct`
  - `PublicBaseUrl` (validated absolute `http`/`https`, no trailing-slash surprises, used by
    share URL builder)
- Replace `AddMcpCommandHandlers()` with `AddReciplexMcp(builder.Configuration)`.
- Keep the existing canonical route: `app.MapMcp("/api/v1/mcp").RequireAuthorization()`
  (the previous `McpController` was mapped under `MapGroup("/api/v1")`). Update
  protected-resource metadata/docs/tests only if they reference a different path.
  Existing global rate limiting/middleware still applies before `MapMcp`.
- Keep existing OIDC/JWT authentication; `RequireAuthorization()` is the outer
  authentication gate. Do not add a second auth system.
- Preserve browser/Origin safety without reimplementing MCP transport rules: keep
  `AllowedHosts` tight and either port the small Origin-equality check as endpoint-aware
  middleware or use a restrictive CORS policy if browser clients are needed. Verify what
  the SDK already enforces before keeping any custom HTTP header validation.

---

## Tool authoring with the SDK

### Workflow tools

One tool class per category/domain (layout may mirror controllers), with ordinary SDK tool
methods:

```csharp
[McpServerToolType]
public sealed class BookTools(IRecipeBooksService books)
{
    [McpServerTool(
        Name = "get_book",
        Title = "Get book",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(
        Category = McpToolCategories.Books,
        Summary = "Read a recipe book's details, permissions, sharing state, and version.",
        Keywords = ["book", "details", "permissions"])]
    [Description("Read a recipe book's details, permissions, sharing state, and version.")]
    public async Task<BookResponse> GetBook(
        [Description("Opaque book key.")] GetBookInput input,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        // resolve caller/account, call domain service, map result
    }
}
```

Rules:

- Inputs are typed request records from the MCP contract (`GetBookInput`, `UpdateRecipeInput`,
  etc.), not `JsonElement`. Use `[Description]` and appropriate schema attributes on fields,
  `[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]` on input records to
  reject unknown fields, and nullable optional fields to preserve "omitted vs empty".
- Outputs are typed result records matching `mcp-design-proposal.md` shapes. The SDK emits
  both `structuredContent` and the compact JSON text block.
- Annotations use SDK `McpServerTool` properties (`ReadOnly`, `Destructive`, `Idempotent`,
  `OpenWorld`, `Title`); no separate annotation model.
- Tool classes inject domain services only — no `ApplicationDbContext`, no controllers,
  no raw `HttpContext` plumbing. Special SDK parameters (`ClaimsPrincipal`, `McpServer`,
  `CancellationToken`, DI services) stay out of the generated input schema.
- `[RequireMcpScope(Scopes.BooksRead)]` (repeatable / params array for multiple scopes)
  declares the scopes a tool accepts. It implements ASP.NET Core
  `IAuthorizationRequirementData` and returns `McpScopeRequirement` instances; the SDK
  collects method/class attributes into `McpServerTool.Metadata` and its authorization
  filters honor `IAuthorizationRequirementData`. `McpScopeAuthorizationHandler` checks the
  normalized scope claims using the same claim-extraction helper as
  `HttpContextExtensions` in `Reciplex.Server.AccessControl`. No hand-written scope check
  in tools and no named-policy boilerplate per tool.
- `[McpToolMetadata]` (or an equally small startup metadata registry) supplies only the
  business fields the SDK does not model: category, summary, keywords. Startup validation
  checks unique valid tool names, known categories/scopes (including scopes found in
  `[RequireMcpScope]` metadata), every workflow tool has a scope attribute, no gateway
  name collisions, and that every registered workflow tool has metadata.

The custom scope attribute stays tiny and reuses ASP.NET Core authorization:

```csharp
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequireMcpScopeAttribute(params string[] scopes)
    : Attribute, IAuthorizationRequirementData
{
    public IReadOnlyList<string> Scopes { get; } = scopes;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
        Scopes.Select(scope => new McpScopeRequirement(scope));
}

public sealed class McpScopeRequirement(string scope) : IAuthorizationRequirement
{
    public string Scope { get; } = scope;
}

public sealed class McpScopeAuthorizationHandler : AuthorizationHandler<McpScopeRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        McpScopeRequirement requirement)
    {
        if (ScopeClaims.TryGetGrantedScopes(context.User, out HashSet<string> granted)
            && granted.Contains(requirement.Scope))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
```

Extract `ScopeClaims.TryGetGrantedScopes` (identity selection + `Scopes.ClaimType`
claims) from `HttpContextExtensions` into a shared helper in
`Reciplex.Server.AccessControl` so HTTP controllers and MCP tools use identical scope
parsing. `services.AddAuthorization()` and the handler registration can be done in
`AddReciplexMcp`; the SDK's `.AddAuthorizationFilters()` is required whenever tools carry
these attributes.

### Schema, validation, and output contracts

- Let the SDK generate the input schema from method parameters/DTOs. Do not hand-write
  schema JSON for the 24 workflow tools. Check the generated schema in snapshot tests:
  camelCase properties, required fields, defaults, bounds, `additionalProperties: false`,
  and descriptions. If a contract keyword (for example a min/max bound) cannot be
  expressed through the SDK/schema attributes, apply a **small schema post-processing
  step** to that tool's descriptor at startup using SDK options rather than replacing the
  generator.
- Binding and unknown-field rejection stay in the SDK/System.Text.Json. Tool/helper code
  performs domain-level validation (non-blank names, partial update with no fields,
  `confirm: true`, etc.) and returns the stable `validation_error` shape.
- Keep the shared output contract: success payload plus shared `ErrorEnvelope`. Where
  the proposal promises `outputSchema: anyOf [success, ErrorEnvelope]`, build that
  descriptor using the SDK's explicit `OutputSchema` option (take the SDK-generated
  success schema and wrap it) or a small `DelegatingMcpServerTool`; do not write a custom
  serializer. If the SDK/protocol cannot express the wrapper for a tool, document the
  deviation in the implementation phase rather than fighting the SDK.
- Remove runtime schema validation from our code. Schema conformance tests are enough;
  runtime validation is the SDK binder plus explicit domain validation.

### Errors and results

Keep the v1 error taxonomy and protocol-vs-tool distinction, implemented through SDK
primitives:

- Protocol failures (malformed JSON-RPC, bad HTTP headers, unknown top-level tool in
  direct mode): let the SDK handle them or throw `McpProtocolException` with the SDK error
  code. No custom JSON-RPC error DTOs.
- Tool execution failures (domain errors, invalid arguments, account resolution,
  conflicts, unknown catalog name in gateway): return a `CallToolResult` with
  `IsError = true`, `StructuredContent = ErrorEnvelope`, and one text block containing the
  compact JSON of the same object.
- Implement a single `AddCallToolFilter` that catches a small `McpToolException`
  (carrying `McpToolError`) and maps it to the `CallToolResult` above; unexpected
  exceptions become `internal_error` with logging and no internal detail; cancellation is
  rethrown. Tools return errors as values or throw `McpToolException`, never hand-build
  transport responses.
- `invoke_tool` must return the target result unchanged (no rewrapping). Implement it
  with SDK `McpServerTool` primitives so pass-through is explicit, not an accident of a
  generic output pipeline.

---

## Progressive disclosure hooks

The SDK owns tool listing/calling; our hooks decide **which SDK tools are exposed** and
**what the gateway tools return**.

### Catalog

`WorkflowToolCatalog` is built at startup from the SDK-created `McpServerTool` instances
(same instances passed to `.WithTools(...)`) plus their `[McpToolMetadata]` and
`[RequireMcpScope]` metadata. It stores:

- `McpServerTool` (whose `ProtocolTool` already contains SDK-generated `name`, `title`,
  `description`, `inputSchema`, `outputSchema`, `annotations`)
- category, summary, keywords
- the tool's `IAuthorizationRequirement` list extracted from `[RequireMcpScope]`

The catalog is immutable and is the source for both discovery responses and invocation
routing. Gateway tools are separate descriptors and are never catalog entries.

### Exposure modes

`Reciplex:Mcp:ToolExposure`:

- `gateway` (default): per-request `ToolCollection` contains only the four gateway tools.
  Workflow tools remain available in `WorkflowToolCatalog` but are not advertised or
  directly callable at the top level.
- `direct`: per-request `ToolCollection` contains only workflow tools visible to the
  caller's scopes; gateway tools are not advertised. Direct `tools/list` is the SDK list
  of those tools.

The gateway tools are ordinary SDK tools (`search_tools`, `list_tools`, `get_tool`,
`invoke_tool`):

- `search_tools` / `list_tools` / `get_tool` read `McpToolCatalogAccess` and return
  `ToolSummary` / tool descriptor data from the SDK `ProtocolTool` plus metadata. Never
  include full schemas in search/list results. `list_tools` uses our cursor codec and
  returns `Page<ToolSummary>`. `get_tool` returns the SDK `ProtocolTool` schema and
  annotations for one permitted tool.
- `invoke_tool` resolves a scope-permitted catalog entry through `McpToolCatalogAccess`,
  validates the outer `{ name, arguments }` shape, and invokes the target SDK
  `McpServerTool.InvokeAsync(...)` with a `RequestContext<CallToolRequestParams>` that
  preserves the current server, user, services, JSON-RPC request, and cancellation token.
  It runs the same execution guard as direct calls and returns the target
  `CallToolResult` as-is. Unknown or out-of-scope names return the gateway
  `unknown_tool` tool result with permitted suggestions; target errors are forwarded.
- In gateway mode, a direct top-level call to a hidden workflow name is not advertised
  (and should resolve as unknown through the SDK/filter); gateway invocation is the only
  path to workflow tools.

Use `AddListToolsFilter` as a defensive layer so list output always matches
`McpToolCatalogAccess`/exposure, but prefer `ConfigureSessionOptions` to set the
`ToolCollection` itself so the SDK's own lookup never sees hidden tools in the first
place. `listChanged: false` remains static; stateless mode has no unsolicited
notifications.

---

## Tool-level security hooks

Security is declarative at the tool level and has three layers:

1. **Transport authentication:** `MapMcp("/api/v1/mcp").RequireAuthorization()` + existing
   OIDC/JWT. Anonymous requests never reach MCP handlers.
2. **Per-tool scope authorization via attributes:** every workflow tool method declares
   `[RequireMcpScope(Scopes.BooksRead)]` (or multiple scopes). `RequireMcpScopeAttribute`
   implements `IAuthorizationRequirementData`; `McpScopeAuthorizationHandler` checks the
   caller's normalized `scope` claims via ASP.NET Core `IAuthorizationService`. Call
   `.AddAuthorizationFilters()` so the SDK enforces these attributes on `tools/list`
   (filters unauthorized tools) and `tools/call`. The SDK requires the attribute handler
   and will fail loudly if auth metadata is present without `AddAuthorizationFilters()`.
3. **Reciplex visibility/unknown semantics:** `McpCallerContextFactory` builds
   `McpCallerContext(Authority, Subject, Scopes)` from the existing claims. The same
   `[RequireMcpScope]` requirements are used by `McpToolCatalogAccess`;
   `IAuthorizationService` evaluates them for visibility so the attribute is the single
   source of truth:
   - `VisibleTools(caller)` / `VisibleInCategory(...)`
   - `TryResolveVisible(caller, name, out descriptor)`
   - `SuggestVisible(caller, unknownName)`
   Out-of-scope and nonexistent names are indistinguishable: both fail resolution;
   suggestions come only from permitted tools. `ConfigureSessionOptions` puts only
   visible tools into the SDK `ToolCollection`; gateway discovery/`invoke_tool` consult
   the same catalog access (`invoke_tool` evaluates the target's authorization
   requirements and returns `unknown_tool` for an out-of-scope name). `McpToolExecutionGuard`
   is shared by the call filter and `invoke_tool` so list/call behavior cannot drift.

Important caveat: the SDK's built-in call authorization filter reports *Access forbidden*
when a tool that did reach dispatch fails its policy, which would reveal that an
out-of-scope tool exists. Keep hidden/out-of-scope tools out of the per-request
`ToolCollection` and normalize gateway lookups to `unknown_tool`; the custom list/call
filters remain a defensive check and own the exception-to-`CallToolResult` mapping, not a
second scope implementation. Domain authorization (book/recipe permissions, account
membership) stays in domain services and is never duplicated in tool handlers.

`McpToolExecutionGuard` / helpers also enforce:

- Account resolution matrix (`account` omitted/one/zero/multiple/foreign/invalid) using
  domain services and `IStringIdProvider`.
- `not_found` without revealing foreign resources; version conflicts include
  `currentVersion` only when readable; queued deletion returns the shared
  `DeletionQueuedResult`.
- Scope mapping from `mcp-design-proposal.md` (`users:read/write`, `books:read/write`,
  `share-requests:read/write`).

---

## Domain helpers to keep

These are not framework code; keep them in `Reciplex.Server.Mcp`:

- `McpCallerContextFactory`, `McpToolCatalogAccess`, `McpToolExecutionGuard`
- `McpAccountResolver`
- `McpCursorCodec` (ASP.NET Core Data Protection, bound to caller/tool/filter/limit)
- Partial-update merge helpers and conflict `currentVersion` read policy
- Domain-result-to-error mapper / `McpToolError` factories
- `McpPublicUrlBuilder` and `PublicBaseUrl` startup validation
- Access-entry status mapping and domain transition calls (retry loop lives in Database)
- Access-entry/account/book/recipe domain prerequisites from `mcp-tool-core-plan.md`
- Gateway search ranking/category catalog logic

Delete the generic schema builder, validator, result serializer, tool base class, invoker
pipeline, and command/handler abstraction from the v1 core plan.

---

## Tests and migration

### Phase 0 — SDK spike and parity check

Before deleting the existing layer, add the SDK packages and a minimal `MapMcp` endpoint,
then verify with the SDK's own `McpClient`:

- 2026-07-28 stateless requests: `server/discover`, `tools/list`, `tools/call`, headers,
  `Mcp-Session-Id` ignored/absent, cancellation.
- `ConfigureSessionOptions` runs per request in stateless mode and can replace
  `ToolCollection` from the authenticated principal.
- Tool binding: typed DTOs, `ClaimsPrincipal`/`CancellationToken` injection, unknown-field
  rejection with `[JsonUnmappedMemberHandling(Disallow)]`, generated schema shape
  (`additionalProperties`, bounds/defaults/descriptions as needed), structured content,
  `CallToolResult` pass-through, `McpToolException`/filter error mapping.
- Output schema override/wrapping (`anyOf [success, ErrorEnvelope]`) works with the
  SDK/protocol, or record the exact fallback.
- Origin/host/CORS behavior of `MapMcp` vs the old `McpOriginFilter`.
- Tool activation resolves scoped domain services from the request scope.
- Custom `[RequireMcpScope]` implementing `IAuthorizationRequirementData` works with
  `AddAuthorizationFilters()`: list filtering, call authorization, multiple scopes,
  missing scope, and an out-of-scope tool absent from `ToolCollection` resolving as
  unknown rather than forbidden.

Record SDK version and any API differences in the implementation notes. Do not build
custom protocol code to work around an SDK gap without re-evaluating the gap.

### Phase 1 — Replace protocol/transport layer

- Add `ModelContextProtocol` + `ModelContextProtocol.AspNetCore` to central package
  management and `Reciplex.Server.Mcp.csproj`.
- Delete the old controller/filters/handlers/models/constants/helpers listed above.
- Implement `AddReciplexMcp`, options binding/validation,
  `MapMcp("/api/v1/mcp")` gating, caller context, and origin/host policy.
- Add `RequireMcpScopeAttribute`, `McpScopeRequirement`,
  `McpScopeAuthorizationHandler`, and `.AddAuthorizationFilters()` wiring.
- Replace controller unit tests with SDK `McpClient`/HTTP integration tests; keep any
  still-useful assertions as endpoint tests.

### Phase 2 — Catalog, gateway tools, exposure, security

- Define `[McpToolMetadata]` + `[RequireMcpScope]` + startup validation.
- Implement `WorkflowToolCatalog`, `McpToolCatalogAccess` (using
  `IAuthorizationService` over the attribute requirements), `McpToolExecutionGuard`.
- Register workflow tools as SDK tools (start with a small set), implement the four
  gateway tools, `search_tools`/`list_tools`/`get_tool`/`invoke_tool` semantics.
- Implement `ConfigureSessionOptions` exposure + list/call filters + authorization
  attributes/handler.
- Test complete scope matrix, out-of-scope = unknown, suggestions, gateway invocation
  parity/pass-through, token footprint (gateway list = 4 tools), direct mode.

### Phases 3–6 — Workflow tools and domain prerequisite slices

Implement the 24 workflow tools using SDK methods and the helpers above, in the same order
as the existing plan:

3. Read/discovery tools (accounts, books, recipes, search).
4. Book/recipe mutations, partial updates, versions, conflicts, deletions.
5. Sharing workflows + domain access-entry transition/listing/pagination prerequisite
   changes.
6. Account mutations, destructive safeguards, docs, end-to-end
   create → update → conflict → search → share → approve → revoke test.

Each phase adds tool methods + metadata + domain helper work; it must not add new
protocol/transport/schema/serialization infrastructure.

### Definition of done / guardrails

- No hand-written JSON-RPC controllers, MCP transport filters, JSON-RPC DTOs, custom tool
  base classes, custom schema generators, or custom result serializers remain.
- Every workflow tool has SDK-generated input schema, SDK annotations, structured output,
  validated metadata, and exactly one declarative `[RequireMcpScope]` source for its
  accepted scopes.
- Gateway `tools/list` is exactly the four gateway tools; direct `tools/list` is only
  scope-visible workflow tools.
- Discovery and invocation use one permission authority; out-of-scope names are
  indistinguishable from unknown names; gateway `invoke_tool` has result/error parity with
  direct calls.
- Error envelopes, `content`/`structuredContent` parity, unknown-field rejection,
  account/version/cursor/sharing behavior, and all v1 invariants are covered by tests.
- Existing domain authorization remains in domain services; no `ApplicationDbContext` or
  raw protocol plumbing in tool classes.
