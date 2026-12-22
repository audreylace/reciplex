using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Mcp.Handlers;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Dependency injection registrations for the MCP server.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MCP JSON-RPC command handlers.
    /// </summary>
    /// <param name="services">the service collection to add handlers to</param>
    /// <returns><paramref name="services"/> with the command handlers registered</returns>
    public static IServiceCollection AddMcpCommandHandlers(this IServiceCollection services)
    {
        services.AddScoped<IMcpCommandHandler, ServerDiscoverHandler>();
        services.AddScoped<IMcpCommandHandler, ToolsListHandler>();
        services.AddScoped<IMcpCommandHandler, ToolsCallHandler>();
        return services;
    }
}
