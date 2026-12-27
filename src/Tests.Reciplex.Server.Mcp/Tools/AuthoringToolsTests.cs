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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            []
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal(RecipeAuthoringGuide.Markdown, GetText(result));
    }

    [Fact]
    public async Task GetRecipeAuthoringGuideAsync_WithWriteScopes_IsListedByGatewayTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: RecipeWriteScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult listResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools
        );
        CallToolResult searchResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "authoring guide" }
        );

        Assert.NotEqual(true, listResult.IsError);
        Assert.Contains(
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            ItemNames(GetStructured(listResult))
        );
        Assert.NotEqual(true, searchResult.IsError);
        Assert.Contains(
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            GetStructured(searchResult)
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString())
        );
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
        CallToolResult listResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools
        );
        Assert.DoesNotContain(
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            ItemNames(GetStructured(listResult))
        );
        CallToolResult invokeResult = await InvokeWorkflowToolAsync(
            client,
            AuthoringTools.ToolNames.GetRecipeAuthoringGuide,
            []
        );
        AssertError(invokeResult, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task GetRecipeAuthoringGuideAsync_UnknownArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: RecipeWriteScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeWorkflowToolAsync(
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
