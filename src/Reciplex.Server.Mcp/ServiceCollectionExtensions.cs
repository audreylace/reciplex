using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Authorization;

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
            })
            .AddAuthorizationFilters();
    }
}
