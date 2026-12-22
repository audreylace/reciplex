using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;

namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Immutable catalog of SDK-registered workflow tools and the single visibility authority.
/// </summary>
public sealed class McpToolCatalog
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IAuthorizationPolicyProvider _policyProvider;

    /// <summary>
    /// Builds and validates the catalog from all SDK-registered tools.
    /// </summary>
    /// <param name="registeredTools">all SDK-registered tool instances</param>
    /// <param name="authorizationService">the authorization service</param>
    /// <param name="policyProvider">the authorization policy provider</param>
    public McpToolCatalog(
        IEnumerable<McpServerTool> registeredTools,
        IAuthorizationService authorizationService,
        IAuthorizationPolicyProvider policyProvider
    )
    {
        ArgumentNullException.ThrowIfNull(registeredTools);
        _authorizationService = authorizationService;
        _policyProvider = policyProvider;

        HashSet<string> names = new(StringComparer.Ordinal);
        HashSet<string> gatewayNames = new(StringComparer.Ordinal);
        List<McpToolEntry> entries = [];
        List<McpServerTool> gatewayTools = [];
        foreach (McpServerTool tool in registeredTools)
        {
            if (tool is null)
            {
                continue;
            }

            string name = tool.ProtocolTool.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException("Registered MCP tool has an empty name.");
            }

            bool isGatewayTool = tool.Metadata.OfType<McpGatewayToolAttribute>().Any();
            if (!names.Add(name))
            {
                bool existingIsGateway = gatewayNames.Contains(name);
                throw new InvalidOperationException(
                    existingIsGateway && isGatewayTool
                        ? $"Duplicate MCP gateway tool name '{name}'."
                    : existingIsGateway || isGatewayTool
                        ? $"MCP workflow tool '{name}' collides with a gateway tool name."
                    : $"Duplicate MCP tool name '{name}'."
                );
            }

            if (isGatewayTool)
            {
                gatewayNames.Add(name);
                gatewayTools.Add(tool);
                continue;
            }

            entries.Add(CreateEntry(tool));
        }

        Entries = [.. entries.OrderBy(static entry => entry.Name, StringComparer.Ordinal)];
        GatewayTools =
        [
            .. gatewayTools.OrderBy(static tool => tool.ProtocolTool.Name, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// All workflow catalog entries in deterministic name order.
    /// </summary>
    public IReadOnlyList<McpToolEntry> Entries { get; private init; }

    /// <summary>
    /// Gateway SDK tools exposed at the top level in gateway exposure.
    /// </summary>
    public IReadOnlyList<McpServerTool> GatewayTools { get; private init; }

    /// <summary>
    /// Resolves a workflow catalog entry by exact name.
    /// </summary>
    /// <param name="name">the tool name</param>
    /// <param name="entry">the matching entry</param>
    /// <returns><c>true</c> when found; otherwise <c>false</c></returns>
    public bool TryGetEntry(string name, out McpToolEntry entry)
    {
        McpToolEntry? match = Entries.FirstOrDefault(entry =>
            string.Equals(entry.Name, name, StringComparison.Ordinal)
        );
        entry = match!;
        return match is not null;
    }

    /// <summary>
    /// Returns permitted workflow tools in deterministic name order.
    /// </summary>
    /// <param name="user">the current caller</param>
    /// <param name="category">optional category filter</param>
    /// <param name="resource">the authorization resource</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the permitted tools</returns>
    public async ValueTask<IReadOnlyList<McpToolEntry>> GetVisibleToolsAsync(
        ClaimsPrincipal? user,
        string? category,
        object? resource,
        CancellationToken cancellationToken = default
    )
    {
        List<McpToolEntry> visible = [];
        foreach (McpToolEntry entry in Entries)
        {
            if (
                category is not null
                && !string.Equals(entry.Metadata.Category, category, StringComparison.Ordinal)
            )
            {
                continue;
            }

            if (await IsAuthorizedAsync(user, entry.Tool.Metadata, resource, cancellationToken))
            {
                visible.Add(entry);
            }
        }

        return visible;
    }

    /// <summary>
    /// Resolves a permitted workflow tool, throwing an unknown-tool error otherwise.
    /// </summary>
    /// <param name="user">the current caller</param>
    /// <param name="name">the requested tool name</param>
    /// <param name="resource">the authorization resource</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the permitted tool entry</returns>
    public async ValueTask<McpToolEntry> RequireVisibleAsync(
        ClaimsPrincipal? user,
        string name,
        object? resource,
        CancellationToken cancellationToken = default
    )
    {
        if (
            TryGetEntry(name, out McpToolEntry entry)
            && await IsAuthorizedAsync(user, entry.Tool.Metadata, resource, cancellationToken)
        )
        {
            return entry;
        }

        throw McpToolException.UnknownTool(name);
    }

    private async ValueTask<bool> IsAuthorizedAsync(
        ClaimsPrincipal? user,
        IReadOnlyList<object> metadata,
        object? resource,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (
            metadata.Any(static item => item is IAllowAnonymous)
            || !HasAuthorizationRequirements(metadata)
        )
        {
            return true;
        }

        AuthorizationPolicy? policy = await CombinePolicyAsync(metadata);
        if (policy is null)
        {
            return true;
        }

        ClaimsPrincipal principal = user ?? new ClaimsPrincipal(new ClaimsIdentity());
        AuthorizationResult result = await _authorizationService.AuthorizeAsync(
            principal,
            resource,
            policy
        );
        return result.Succeeded;
    }

    private async ValueTask<AuthorizationPolicy?> CombinePolicyAsync(IReadOnlyList<object> metadata)
    {
        AuthorizationPolicy? policy = await AuthorizationPolicy.CombineAsync(
            _policyProvider,
            metadata.OfType<IAuthorizeData>(),
            metadata.OfType<AuthorizationPolicy>()
        );

        AuthorizationPolicyBuilder? builder = null;
        foreach (object item in metadata)
        {
            if (item is not IAuthorizationRequirementData requirementData)
            {
                continue;
            }

            builder ??= new AuthorizationPolicyBuilder();
            foreach (IAuthorizationRequirement requirement in requirementData.GetRequirements())
            {
                builder.AddRequirements(requirement);
            }
        }

        if (builder is null)
        {
            return policy;
        }

        AuthorizationPolicy combined = builder.Build();
        return policy is null ? combined : AuthorizationPolicy.Combine(policy, combined);
    }

    private static McpToolEntry CreateEntry(McpServerTool tool)
    {
        string name = tool.ProtocolTool.Name;
        List<McpToolMetadataAttribute> metadata = tool
            .Metadata.OfType<McpToolMetadataAttribute>()
            .ToList();
        if (metadata.Count != 1)
        {
            throw new InvalidOperationException(
                $"MCP workflow tool '{name}' must declare exactly one [McpToolMetadata] attribute."
            );
        }

        McpToolMetadataAttribute toolMetadata = metadata[0];
        if (!McpToolCategories.IsKnown(toolMetadata.Category))
        {
            throw new InvalidOperationException(
                $"MCP workflow tool '{name}' has unknown category '{toolMetadata.Category}'."
            );
        }

        if (string.IsNullOrWhiteSpace(toolMetadata.Summary))
        {
            throw new InvalidOperationException(
                $"MCP workflow tool '{name}' must declare a non-empty metadata summary."
            );
        }

        if (!HasAuthorizationRequirements(tool.Metadata))
        {
            throw new InvalidOperationException(
                $"MCP workflow tool '{name}' must declare authorization requirements (for example [RequireMcpScope])."
            );
        }

        return new McpToolEntry(tool, toolMetadata);
    }

    private static bool HasAuthorizationRequirements(IReadOnlyList<object> metadata) =>
        metadata.Any(static item => item is IAuthorizeData or AuthorizationPolicy)
        || metadata
            .OfType<IAuthorizationRequirementData>()
            .SelectMany(static data => data.GetRequirements())
            .Any();
}
