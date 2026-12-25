using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Books;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Discovery;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Filters;
using Reciplex.Server.Mcp.Gateway;
using Reciplex.Server.Mcp.Recipes;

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
        services.AddAuthorization();
        services.AddHttpContextAccessor();
        services.AddSingleton<IAuthorizationHandler, McpScopeAuthorizationHandler>();
        services.AddSingleton<McpToolCatalog>();
        services.AddSingleton<McpAccountResolver>();
        services.AddSingleton<AccountConflictMapper>();
        services.AddSingleton<McpPublicUrlBuilder>();
        services.AddSingleton<McpBookMapper>();
        services.AddSingleton<BookConflictMapper>();
        services.AddSingleton<McpRecipeMapper>();
        services.AddSingleton<McpSearchMapper>();
        services.AddSingleton<RecipeConflictMapper>();
        services.AddScoped<McpToolResultMapper>();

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
            .WithTools<ListToolsTool>(gatewaySerializerOptions)
            .WithTools<GetToolTool>(gatewaySerializerOptions)
            .WithTools<InvokeToolTool>(gatewaySerializerOptions)
            .WithTools<ListMyAccountsTool>(gatewaySerializerOptions)
            .WithTools<CreateAccountTool>(gatewaySerializerOptions)
            .WithTools<UpdateAccountTool>(gatewaySerializerOptions)
            .WithTools<DeleteAccountTool>(gatewaySerializerOptions)
            .WithTools<ListBooksTool>(gatewaySerializerOptions)
            .WithTools<GetBookTool>(gatewaySerializerOptions)
            .WithTools<CreateBookTool>(gatewaySerializerOptions)
            .WithTools<UpdateBookTool>(gatewaySerializerOptions)
            .WithTools<DeleteBookTool>(gatewaySerializerOptions)
            .WithTools<RotateBookShareLinkTool>(gatewaySerializerOptions)
            .WithTools<DisableBookShareLinkTool>(gatewaySerializerOptions)
            .WithTools<ListRecipesTool>(gatewaySerializerOptions)
            .WithTools<GetRecipeTool>(gatewaySerializerOptions)
            .WithTools<CreateRecipeTool>(gatewaySerializerOptions)
            .WithTools<UpdateRecipeTool>(gatewaySerializerOptions)
            .WithTools<DeleteRecipeTool>(gatewaySerializerOptions)
            .WithTools<SearchLibraryTool>(gatewaySerializerOptions)
            .AddAuthorizationFilters()
            .WithRequestFilters(filters =>
            {
                filters.AddCallToolFilter(McpToolErrorFilter.MapToolErrors);
            });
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
