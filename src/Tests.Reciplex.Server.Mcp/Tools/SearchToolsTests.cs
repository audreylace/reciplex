using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Search;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class SearchToolsTests
{
    [Fact]
    public async Task SearchToolsAsync_NoFilters_ReturnsPermittedCategoryOverview()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.SearchTools);

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("overview", structured.GetProperty("mode").GetString());
        Assert.False(structured.TryGetProperty("matches", out _));
        Assert.False(structured.TryGetProperty("hasMore", out _));
        JsonElement categories = structured.GetProperty("categories");
        Assert.Equal(
            [McpToolCategories.Books, McpToolCategories.Recipes, McpToolCategories.Discovery],
            categories
                .EnumerateArray()
                .Select(category => category.GetProperty("name").GetString()!)
                .ToArray()
        );
        foreach (JsonElement category in categories.EnumerateArray())
        {
            string[] propertyNames = category
                .EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(["name", "summary", "toolCount"], propertyNames);
            Assert.Equal(
                McpToolCategories.GetSummary(category.GetProperty("name").GetString()!),
                category.GetProperty("summary").GetString()
            );
            Assert.True(category.GetProperty("toolCount").GetInt32() > 0);
        }

        Assert.DoesNotContain("list_books", structured.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public async Task SearchToolsAsync_WhitespaceQuery_ReturnsOverview(string query)
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = query }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("overview", structured.GetProperty("mode").GetString());
        Assert.True(structured.TryGetProperty("categories", out _));
        Assert.False(structured.TryGetProperty("matches", out _));
    }

    [Fact]
    public async Task SearchToolsAsync_Query_RanksMatchesAndReturnsCompactSummaries()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "alpha", ["limit"] = 10 }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
        JsonElement matches = structured.GetProperty("matches");
        Assert.Equal(
            [
                "alpha",
                "a_alpha_tool",
                "alpha_beta",
                "my_alpha_tool",
                "description_match",
                "zeta_desc",
            ],
            matches
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
        foreach (JsonElement match in matches.EnumerateArray())
        {
            string[] propertyNames = match
                .EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(["annotations", "category", "name", "summary"], propertyNames);
            Assert.False(match.TryGetProperty("inputSchema", out _));
            Assert.False(match.TryGetProperty("outputSchema", out _));
        }

        JsonElement exact = matches[0];
        Assert.Equal(McpToolCategories.Books, exact.GetProperty("category").GetString());
        Assert.Equal("Exact name tool.", exact.GetProperty("summary").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_WithQueryAndCategory_ReturnsOnlyCategoryMatches()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?>
            {
                ["query"] = "alpha",
                ["category"] = McpToolCategories.Recipes,
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.Equal(
            ["a_alpha_tool", "my_alpha_tool"],
            structured
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_WithCategoryOnly_ReturnsNameOrderedMatches()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Books }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.Equal(
            ["alpha", "alpha_beta", "gamma", "get_book", "list_books"],
            structured
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_WithLimit_ReturnsRequestedPageAndHasMore()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "alpha", ["limit"] = 2 }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(
            ["alpha", "a_alpha_tool"],
            structured
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
        Assert.True(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_WithDefaultLimit_ReturnsFiveMatchesAndHasMore()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "alpha" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(
            ["alpha", "a_alpha_tool", "alpha_beta", "my_alpha_tool", "description_match"],
            structured
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
        Assert.True(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_WithLimitEqualVisibleMatches_ExcludesHiddenToolsFromHasMore()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "alpha", ["limit"] = 6 }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(6, structured.GetProperty("matches").GetArrayLength());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
        Assert.DoesNotContain("secret_alpha", structured.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchToolsAsync_HiddenToolQuery_ReturnsNoMatches()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "secret" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.Empty(structured.GetProperty("matches").EnumerateArray());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_BuiltInToolMatch_ReturnsSdkAnnotations()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "list_books" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement match = GetStructured(result).GetProperty("matches")[0];
        Assert.Equal(BooksTools.ToolNames.ListBooks, match.GetProperty("name").GetString());
        Assert.Equal(McpToolCategories.Books, match.GetProperty("category").GetString());
        JsonElement annotations = match.GetProperty("annotations");
        Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());
        Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());
    }

    [Theory]
    [InlineData("list_books")]
    [InlineData("list books")]
    [InlineData("list-books")]
    [InlineData("LIST_BOOKS")]
    public async Task SearchToolsAsync_ToolNameWithDifferentSeparators_MatchesTool(string query)
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = query }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement firstMatch = GetStructured(result).GetProperty("matches")[0];
        Assert.Equal(BooksTools.ToolNames.ListBooks, firstMatch.GetProperty("name").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_PunctuationOnlyQuery_ReturnsNoMatches()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "***" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Empty(structured.GetProperty("matches").EnumerateArray());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_FtsOperatorText_IsTreatedAsLiteralTokens()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "\"alpha\" OR \"gamma\"" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.Empty(structured.GetProperty("matches").EnumerateArray());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Theory]
    [InlineData("category", "not-a-category")]
    [InlineData("category", 5)]
    [InlineData("limit", 0)]
    [InlineData("limit", 11)]
    [InlineData("limit", "many")]
    public async Task SearchToolsAsync_InvalidArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue
    )
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task SearchToolsAsync_QueryTooLong_ReturnsValidationError()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = new string('a', 201) }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("query", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_QueryWrongType_ReturnsValidationError()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = 5 }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task SearchToolsAsync_UnknownArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_WhitespaceQueryWithCategory_ReturnsCategoryMatches()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?>
            {
                ["query"] = " ",
                ["category"] = McpToolCategories.Recipes,
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("matches", structured.GetProperty("mode").GetString());
        Assert.Equal(
            ["a_alpha_tool", "get_recipe", "list_recipes", "my_alpha_tool"],
            structured
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString()!)
                .ToArray()
        );
    }

    [Fact]
    public async Task SearchToolsAsync_QueryMatchingCategory_ReturnsCategoryTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead]
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "sharing" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement match = GetStructured(result).GetProperty("matches")[0];
        Assert.Equal(SharingTools.ToolNames.CheckBookAccess, match.GetProperty("name").GetString());
        Assert.Equal(McpToolCategories.Sharing, match.GetProperty("category").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_QueryMatchingGatewayName_ReturnsNoGatewayTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "list_tools" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Empty(structured.GetProperty("matches").EnumerateArray());
        Assert.False(structured.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task SearchToolsAsync_QueryAtMaxLength_IsAccepted()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = new string('a', 200) }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("matches", GetStructured(result).GetProperty("mode").GetString());
    }

    [Fact]
    public async Task SearchToolsAsync_ListedDescriptor_ExposesSearchInputSchema()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();
        McpClientTool tool = Assert.Single(
            tools,
            candidate => candidate.Name == GatewayTools.ToolNames.SearchTools
        );

        JsonElement properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
        Assert.True(properties.TryGetProperty("query", out JsonElement query));
        AssertSchemaType(query, "string");
        Assert.True(properties.TryGetProperty("category", out JsonElement category));
        AssertSchemaType(category, "string");
        Assert.True(properties.TryGetProperty("limit", out JsonElement limit));
        AssertSchemaType(limit, "integer");
        JsonElement outputProperties = tool.ProtocolTool.OutputSchema!.Value.GetProperty(
            "properties"
        );
        Assert.True(outputProperties.TryGetProperty("mode", out _));
        Assert.True(outputProperties.TryGetProperty("categories", out _));
        Assert.True(outputProperties.TryGetProperty("matches", out _));
        Assert.True(outputProperties.TryGetProperty("hasMore", out _));
    }

    [Fact]
    public async Task SearchIndex_SearchAsync_ConcurrentCallsReturnConsistentResults()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        McpToolSearchIndex searchIndex = host.Services.GetRequiredService<McpToolSearchIndex>();
        string[] permittedNames =
        [
            "alpha",
            "a_alpha_tool",
            "alpha_beta",
            "my_alpha_tool",
            "description_match",
            "zeta_desc",
        ];

        string[][] results = await Task.WhenAll(
            Enumerable
                .Range(0, 16)
                .Select(async _ =>
                    (await searchIndex.SearchAsync("alpha", permittedNames)).ToArray()
                )
        );

        string[] expected =
        [
            "alpha",
            "a_alpha_tool",
            "alpha_beta",
            "my_alpha_tool",
            "description_match",
            "zeta_desc",
        ];
        Assert.All(results, names => Assert.Equal(expected, names));
    }

    [Fact]
    public async Task SearchIndex_SearchAsyncWithNoPermittedNames_ReturnsEmpty()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        McpToolSearchIndex searchIndex = host.Services.GetRequiredService<McpToolSearchIndex>();

        IReadOnlyList<string> names = await searchIndex.SearchAsync("alpha", []);

        Assert.Empty(names);
    }

    [Fact]
    public async Task SearchIndex_SearchAsyncBeforeInitialization_ThrowsInvalidOperationException()
    {
        await using McpToolSearchIndex searchIndex = new();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            searchIndex.SearchAsync("alpha", ["alpha"])
        );
    }

    [Fact]
    public async Task SearchIndex_InitializeTwice_ThrowsInvalidOperationException()
    {
        await using McpTestHost host = await StartSearchHostAsync();
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();
        await using McpToolSearchIndex searchIndex = new();
        await searchIndex.InitializeAsync(catalog.Entries);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            searchIndex.InitializeAsync(catalog.Entries)
        );
    }

    private static Task<McpTestHost> StartSearchHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<SearchTestTools>()
        );

    private static void AssertSchemaType(JsonElement schema, string expectedType)
    {
        JsonElement type = schema.GetProperty("type");
        if (type.ValueKind == JsonValueKind.Array)
        {
            Assert.Contains(expectedType, type.EnumerateArray().Select(item => item.GetString()));
        }
        else
        {
            Assert.Equal(expectedType, type.GetString());
        }
    }
}
