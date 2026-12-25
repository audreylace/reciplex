using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp.Catalog;

public sealed class McpToolCatalogTests
{
    [Fact]
    public async Task TryGetEntry_GatewayToolNames_ReturnsFalse()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();

        string[] gatewayNames = [.. catalog.GatewayTools.Select(tool => tool.ProtocolTool.Name)];
        Assert.Equal(
            [
                GatewayTools.ToolNames.GetTool,
                GatewayTools.ToolNames.InvokeTool,
                GatewayTools.ToolNames.ListTools,
            ],
            gatewayNames
        );
        foreach (string gatewayName in gatewayNames)
        {
            Assert.False(catalog.TryGetEntry(gatewayName, out _));
        }
    }

    [Theory]
    [InlineData(typeof(MissingMetadataTools), "metadata")]
    [InlineData(typeof(MissingScopeTools), "RequireMcpScope")]
    [InlineData(typeof(DuplicateToolNamesTools), "Duplicate")]
    [InlineData(typeof(GatewayCollisionTools), "collides")]
    [InlineData(typeof(UnknownCategoryTools), "category")]
    public async Task McpToolCatalog_InvalidRegisteredTool_ThrowsExceptionWithMessage(
        Type toolType,
        string expectedMessageFragment
    )
    {
        await using McpTestHost host = await StartHostWithToolTypeAsync(toolType);

        Exception exception = Assert.ThrowsAny<Exception>(() =>
            host.Services.GetRequiredService<McpToolCatalog>()
        );

        Assert.Contains(
            expectedMessageFragment,
            exception.ToString(),
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static Task<McpTestHost> StartHostWithToolTypeAsync(Type toolType)
    {
        return McpTestHost.StartAsync(configureMcp: mcp =>
        {
            if (toolType == typeof(MissingMetadataTools))
            {
                mcp.WithTools<MissingMetadataTools>();
            }
            else if (toolType == typeof(MissingScopeTools))
            {
                mcp.WithTools<MissingScopeTools>();
            }
            else if (toolType == typeof(DuplicateToolNamesTools))
            {
                mcp.WithTools<DuplicateToolNamesTools>();
            }
            else if (toolType == typeof(GatewayCollisionTools))
            {
                mcp.WithTools<GatewayCollisionTools>();
            }
            else if (toolType == typeof(UnknownCategoryTools))
            {
                mcp.WithTools<UnknownCategoryTools>();
            }
            else
            {
                throw new InvalidOperationException($"Unexpected tool type '{toolType}'.");
            }
        });
    }
}
