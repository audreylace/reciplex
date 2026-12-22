using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Filters;
using Reciplex.Server.Mcp.Gateway;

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
    /// <returns>the MCP server builder for registering tools</returns>
    public static IMcpServerBuilder AddReciplexMcp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization();
        services.AddSingleton<IAuthorizationHandler, McpScopeAuthorizationHandler>();
        services.AddSingleton<McpToolCatalog>();
        services.AddScoped<McpToolResultMapper>();
        services.AddHostedService<McpCatalogStartupValidator>();

        JsonSerializerOptions gatewaySerializerOptions = new(McpJsonUtilities.DefaultOptions)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        return services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = "Reciplex",
                    Version =
                        typeof(ServiceCollectionExtensions).Assembly.GetName().Version?.ToString()
                        ?? "0.0.0",
                };
                options.Capabilities = new ServerCapabilities
                {
                    Tools = new ToolsCapability { ListChanged = false },
                };
            })
            .WithHttpTransport(options =>
            {
                options.Stateless = true;
                options.ConfigureSessionOptions = ConfigureSessionOptions;
            })
            .WithTools<McpGatewayTools>(gatewaySerializerOptions)
            .AddAuthorizationFilters()
            .WithRequestFilters(filters =>
            {
                filters.AddCallToolFilter(McpToolErrorFilter.MapToolErrors);
            });
    }

    private static Task ConfigureSessionOptions(
        HttpContext httpContext,
        McpServerOptions options,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        McpToolCatalog catalog = httpContext.RequestServices.GetRequiredService<McpToolCatalog>();
        McpServerPrimitiveCollection<McpServerTool> toolCollection = new();
        foreach (McpServerTool tool in catalog.GatewayTools)
        {
            toolCollection.Add(tool);
        }

        options.ToolCollection = toolCollection;
        return Task.CompletedTask;
    }
}
