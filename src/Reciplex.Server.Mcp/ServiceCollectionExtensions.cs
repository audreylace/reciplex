using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Content;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Metrics;
using Reciplex.Server.Mcp.Options;
using Reciplex.Server.Mcp.Search;
using Reciplex.Server.Mcp.Tools;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Dependency injection registrations for the MCP server.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the stateless Reciplex MCP server and its tool authorization support.
    /// </summary>
    /// <param name="services">the service collection to add the MCP server to</param>
    /// <param name="serverInfoOptions">optional server implementation metadata</param>
    /// <returns>the MCP server builder for registering tools</returns>
    public static IMcpServerBuilder AddReciplexMcp(
        this IServiceCollection services,
        McpServerInfoOptions? serverInfoOptions = null
    )
    {
        McpServerInfoOptions serverInfo = serverInfoOptions ?? new();
        services.AddAuthorization();
        services.AddHttpContextAccessor();
        services
            .AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, McpUnavailableAuthenticationHandler>(
                McpEndpointExtensions.UnavailableAuthenticationScheme,
                null
            );
        services.AddSingleton<IAuthorizationHandler, McpScopeAuthorizationHandler>();
        services.AddSingleton<McpToolCatalog>();
        services.AddSingleton<McpToolSearchIndex>();
        services.AddHostedService<McpToolSearchIndexInitializer>();
        services.AddSingleton<McpAccountResolver>();
        services.AddSingleton<McpPublicUrlBuilder>();
        services.AddSingleton<McpToolMetrics>();
        services.AddScoped<McpToolResultMapper>();

        JsonSerializerOptions mcpToolSerializerOptions = new(McpJsonUtilities.DefaultOptions)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        return services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = serverInfo.Name,
                    Title = serverInfo.Title,
                    Description = serverInfo.Description,
                    Version = GetServerVersion(),
                };
                options.Capabilities = new ServerCapabilities
                {
                    Tools = new ToolsCapability { ListChanged = false },
                };
                options.ServerInstructions = string.IsNullOrWhiteSpace(serverInfo.Instructions)
                    ? ServerInstructions.Markdown
                    : serverInfo.Instructions;
            })
            .WithHttpTransport(options =>
            {
                options.Stateless = true;
                options.ConfigureSessionOptions = ConfigureSessionOptions;
            })
            .WithTools<AuthoringTools>(mcpToolSerializerOptions)
            .WithTools<GatewayTools>(mcpToolSerializerOptions)
            .WithTools<AccountsTools>(mcpToolSerializerOptions)
            .WithTools<BooksTools>(mcpToolSerializerOptions)
            .WithTools<RecipesTools>(mcpToolSerializerOptions)
            .WithTools<TrashTools>(mcpToolSerializerOptions)
            .WithTools<DiscoveryTools>(mcpToolSerializerOptions)
            .WithTools<SharingTools>(mcpToolSerializerOptions)
            .AddAuthorizationFilters()
            .WithRequestFilters(filters =>
            {
                filters.AddCallToolFilter(McpToolErrorFilter.MapToolErrors);
            });
    }

    /// <summary>
    /// Gets the server assembly's informational version.
    /// </summary>
    /// <returns>the informational version, or the assembly version fallback</returns>
    private static string GetServerVersion()
    {
        Assembly assembly = typeof(ServiceCollectionExtensions).Assembly;
        return assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";
    }

    /// <summary>
    /// Configures the MCP session tool collection from the gateway tools.
    /// </summary>
    /// <param name="httpContext">the current HTTP context</param>
    /// <param name="options">the MCP server options to configure</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>a completed task</returns>
    private static Task ConfigureSessionOptions(
        HttpContext httpContext,
        McpServerOptions options,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        McpToolCatalog catalog = httpContext.RequestServices.GetRequiredService<McpToolCatalog>();
        McpServerPrimitiveCollection<McpServerTool> toolCollection = [.. catalog.GatewayTools];

        options.ToolCollection = toolCollection;
        return Task.CompletedTask;
    }
}
