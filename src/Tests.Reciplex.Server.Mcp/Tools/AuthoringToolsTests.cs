using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Content;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class AuthoringToolsTests
{
    private static readonly string[] RecipeWriteScopes = [Scopes.BooksRead, Scopes.BooksWrite];

    [Fact]
    public async Task GetRecipeAuthoringGuideAsync_ReturnsGuideText()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: RecipeWriteScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal(RecipeAuthoringGuide.Markdown, GetText(result));
    }

    [Theory]
    [InlineData(Scopes.BooksRead)]
    [InlineData(Scopes.BooksWrite)]
    public async Task GetRecipeAuthoringGuideAsync_MissingRequiredScope_IsNotExposed(string scope)
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [scope]);
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();
        Assert.DoesNotContain(
            tools,
            tool => tool.Name == AuthoringTools.ToolNames.GetRecipeAuthoringGuide
        );
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            CallGatewayAsync(client, AuthoringTools.ToolNames.GetRecipeAuthoringGuide)
        );
    }

    [Fact]
    public async Task GetRecipeAuthoringGuideAsync_UnknownArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: RecipeWriteScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            new Dictionary<string, object?> { ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    private static string GetText(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
}
