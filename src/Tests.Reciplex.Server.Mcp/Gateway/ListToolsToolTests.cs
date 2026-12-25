using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Books;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Discovery;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using Reciplex.Server.Mcp.Recipes;
using static Tests.Reciplex.Server.Mcp.Gateway.McpGatewayTestHelper;

namespace Tests.Reciplex.Server.Mcp.Gateway;

public sealed class ListToolsToolTests
{
    [Fact]
    public async Task ListToolsAsync_DefaultHost_ReturnsGatewayToolsWithAnnotations()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();

        Assert.Equal(
            [GetToolTool.ToolName, InvokeToolTool.ToolName, ListToolsTool.ToolName],
            tools.Select(tool => tool.Name).ToArray()
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == ListToolsTool.ToolName),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == GetToolTool.ToolName),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == InvokeToolTool.ToolName),
            readOnly: false,
            destructive: true,
            idempotent: false,
            openWorld: false
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithPagingTools_ReturnsCompactSummariesInNameOrder()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement items = structured.GetProperty("items");
        Assert.Equal(
            [
                GetBookTool.ToolName,
                GetRecipeTool.ToolName,
                ListBooksTool.ToolName,
                ListRecipesTool.ToolName,
                "p_alpha",
                "p_beta",
                "p_delta",
                "p_epsilon",
                "p_gamma",
                SearchLibraryTool.ToolName,
            ],
            items.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray()
        );
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        foreach (JsonElement item in items.EnumerateArray())
        {
            string[] propertyNames = item.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(["annotations", "category", "name", "summary"], propertyNames);
            Assert.False(item.TryGetProperty("description", out _));
            Assert.False(item.TryGetProperty("inputSchema", out _));
            Assert.False(item.TryGetProperty("outputSchema", out _));
        }
    }

    [Fact]
    public async Task ListToolsAsync_WithCategoryFilter_ReturnsMatchingTools()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Recipes }
        );

        Assert.Equal(
            [GetRecipeTool.ToolName, ListRecipesTool.ToolName, "p_delta", "p_gamma"],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithEmptyCategory_ReturnsEmptyPage()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Accounts }
        );

        JsonElement structured = GetStructured(result);
        Assert.Empty(structured.GetProperty("items").EnumerateArray());
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task ListToolsAsync_WithInvalidCategory_ReturnsValidationError()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["category"] = "not-a-category" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task ListToolsAsync_WithLimit_ReturnsFirstPageAndCursor()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal([GetBookTool.ToolName, GetRecipeTool.ToolName], ItemNames(structured));
        Assert.Equal(GetRecipeTool.ToolName, structured.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task ListToolsAsync_WithCursor_ReturnsNextPage()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_beta" }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(structured));
        Assert.Equal("p_epsilon", structured.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task ListToolsAsync_WithSecondPageCursor_ReturnsLastPageWithoutCursor()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_epsilon" }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(["p_gamma", SearchLibraryTool.ToolName], ItemNames(structured));
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task ListToolsAsync_WithChangedLimitAndCursor_UsesRequestLimit()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 3, ["cursor"] = "p_beta" }
        );

        Assert.Equal(["p_delta", "p_epsilon", "p_gamma"], ItemNames(GetStructured(result)));
    }

    [Fact]
    public async Task ListToolsAsync_WithChangedCategoryAndCursor_FiltersFromBoundary()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?>
            {
                ["category"] = McpToolCategories.Recipes,
                ["cursor"] = "p_beta",
            }
        );

        Assert.Equal(["p_delta", "p_gamma"], ItemNames(GetStructured(result)));
    }

    [Fact]
    public async Task ListToolsAsync_WithMissingCursorBoundary_ReturnsToolsAfterBoundary()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_beta_removed" }
        );

        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(GetStructured(result)));
    }

    [Theory]
    [InlineData("cursor", " ")]
    [InlineData("limit", 0)]
    [InlineData("limit", 51)]
    [InlineData("limit", "many")]
    public async Task ListToolsAsync_InvalidPagingArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue
    )
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            ListToolsTool.ToolName,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task ListToolsAsync_WithReadScope_ListsReadableScopedTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        Assert.Equal(
            [
                "book_read",
                GetBookTool.ToolName,
                GetRecipeTool.ToolName,
                ListBooksTool.ToolName,
                ListRecipesTool.ToolName,
                SearchLibraryTool.ToolName,
            ],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithReadAndWriteScopes_ListsReadableScopedTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        Assert.Equal(
            [
                "book_dual",
                "book_read",
                "book_read_secret",
                "book_write",
                "create_book",
                "create_recipe",
                "delete_book",
                "delete_recipe",
                "disable_book_share_link",
                GetBookTool.ToolName,
                GetRecipeTool.ToolName,
                ListBooksTool.ToolName,
                ListRecipesTool.ToolName,
                "rotate_book_share_link",
                SearchLibraryTool.ToolName,
                UpdateBookTool.ToolName,
                "update_recipe",
            ],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithScopedTools_DoesNotListGatewayTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        string[] gatewayNames =
        [
            GetToolTool.ToolName,
            InvokeToolTool.ToolName,
            ListToolsTool.ToolName,
        ];
        Assert.DoesNotContain(ItemNames(GetStructured(result)), gatewayNames.Contains);
    }

    [Fact]
    public async Task ListToolsAsync_WithBooksReadScope_DoesNotListAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        Assert.DoesNotContain(
            ListMyAccountsTool.ToolName,
            GetStructured(result)
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString())
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersReadScope_ListsOnlyReadAccountTool()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.UsersRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal([ListMyAccountsTool.ToolName], accountNames);
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersReadAndWriteScopes_ListsAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite]
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal(
            ["create_account", "delete_account", ListMyAccountsTool.ToolName, "update_account"],
            accountNames
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersWriteScopeOnly_ListsNoAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.UsersWrite]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, ListToolsTool.ToolName);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Empty(accountNames);
    }

    private static void AssertGatewayAnnotations(
        McpClientTool tool,
        bool readOnly,
        bool destructive,
        bool idempotent,
        bool openWorld
    )
    {
        ToolAnnotations annotations = Assert.IsType<ToolAnnotations>(tool.ProtocolTool.Annotations);
        Assert.Equal(readOnly, annotations.ReadOnlyHint);
        Assert.Equal(destructive, annotations.DestructiveHint);
        Assert.Equal(idempotent, annotations.IdempotentHint);
        Assert.Equal(openWorld, annotations.OpenWorldHint);
    }
}
