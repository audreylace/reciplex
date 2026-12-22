using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Handlers;

namespace Tests.Reciplex.Server.Mcp;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddMcpCommandHandlers_RegistersAllCommandHandlers()
    {
        ServiceCollection services = new();
        services.AddMcpCommandHandlers();
        using ServiceProvider serviceProvider = services.BuildServiceProvider();
        using IServiceScope scope = serviceProvider.CreateScope();

        string[] methods = scope
            .ServiceProvider.GetServices<IMcpCommandHandler>()
            .Select(handler => handler.Method)
            .OrderBy(method => method, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [McpMethods.ServerDiscover, McpMethods.ToolsCall, McpMethods.ToolsList],
            methods
        );
    }
}
