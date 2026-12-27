using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Immutable catalog of SDK-registered workflow tools and the single visibility authority.
/// </summary>
public sealed class McpToolCatalog
{
    /// <summary>
    /// Service responsible for evaluating authorization policies
    /// </summary>
    private readonly IAuthorizationService _authorizationService;

    /// <summary>
    /// The authorization policy provider used to combine policy data.
    /// </summary>
    private readonly IAuthorizationPolicyProvider _policyProvider;

    /// <summary>
    /// All workflow catalog entries in deterministic name order.
    /// </summary>
    public IReadOnlyList<McpToolEntry> Entries { get; private init; }

    /// <summary>
    /// Gateway SDK tools exposed at the top level in gateway exposure.
    /// </summary>
    public IReadOnlyList<McpServerTool> GatewayTools { get; private init; }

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

        HashSet<string> names = [with(StringComparer.Ordinal)];
        HashSet<string> gatewayNames = [with(StringComparer.Ordinal)];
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

            McpServerTool catalogTool = tool;
            if (isGatewayTool)
            {
                gatewayNames.Add(name);
                gatewayTools.Add(catalogTool);
                continue;
            }

            new McpToolValidator().ValidateAndThrow(tool);
            McpToolCategoryAttribute metadata = tool
                .Metadata.OfType<McpToolCategoryAttribute>()
                .Single();
            entries.Add(new McpToolEntry(catalogTool, metadata));
        }

        Entries = [.. entries.OrderBy(static entry => entry.Name, StringComparer.Ordinal)];
        GatewayTools =
        [
            .. gatewayTools.OrderBy(static tool => tool.ProtocolTool.Name, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Resolves a workflow catalog entry by exact name.
    /// </summary>
    /// <param name="name">the tool name</param>
    /// <param name="entry">the matching entry</param>
    /// <returns><c>true</c> when found; otherwise <c>false</c></returns>
    private bool TryGetEntry(string name, [NotNullWhen(true)] out McpToolEntry? entry)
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
    /// <returns>the permitted tools</returns>
    public async ValueTask<IReadOnlyList<McpToolEntry>> GetVisibleToolsAsync(
        ClaimsPrincipal? user,
        string? category,
        object? resource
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

            if (await IsAuthorizedAsync(user, entry.Tool.Metadata, resource))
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
    /// <returns>the permitted tool entry</returns>
    public async ValueTask<McpToolEntry> RequireVisibleAsync(
        ClaimsPrincipal? user,
        string name,
        object? resource
    )
    {
        if (
            TryGetEntry(name, out McpToolEntry? entry)
            && await IsAuthorizedAsync(user, entry.Tool.Metadata, resource)
        )
        {
            return entry;
        }

        throw McpToolException.UnknownTool(name);
    }

    /// <summary>
    /// Determines whether the caller is authorized to see a tool with the given metadata.
    /// </summary>
    /// <param name="user">the current caller</param>
    /// <param name="metadata">the tool metadata attributes</param>
    /// <param name="resource">the authorization resource</param>
    /// <returns><c>true</c> when authorized; otherwise <c>false</c></returns>
    private async ValueTask<bool> IsAuthorizedAsync(
        ClaimsPrincipal? user,
        IReadOnlyList<object> metadata,
        object? resource
    )
    {
        if (!McpToolValidator.HasMcpScopeRequirements(metadata))
        {
            return false;
        }

        AuthorizationPolicy? policy = await CombinePolicyAsync(metadata);
        if (policy is null)
        {
            return false;
        }

        ClaimsPrincipal principal = user ?? new ClaimsPrincipal(new ClaimsIdentity());
        AuthorizationResult result = await _authorizationService.AuthorizeAsync(
            principal,
            resource,
            policy
        );
        return result.Succeeded;
    }

    /// <summary>
    /// Combines authorization policy data and requirement data from tool metadata.
    /// </summary>
    /// <param name="metadata">the tool metadata attributes</param>
    /// <returns>the combined policy, or <c>null</c> when none is required</returns>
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
}
