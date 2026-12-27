using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using Reciplex.Server.SearchExporter;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using static Tests.Reciplex.Server.Mcp.Tools.RecipeTestData;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class DiscoveryToolsTests
{
    private static readonly string[] TwoBookKeys = ["key-10", "key-11"];
    private static readonly string[] BookAndRecipeKinds = ["book", "recipe"];
    private static readonly string[] SingleBookKey = ["key-10"];

    [Fact]
    public async Task SearchLibraryAsync_MixedResults_ReturnsUnifiedItemsInRelevanceOrder()
    {
        IUsersService usersService = CreateAliceUsersService();
        SearchResultDao searchResult = CreateMixedResult();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(searchResult)],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextOffset", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(3, items.Length);

        JsonElement recipe = items[0];
        Assert.Equal(
            ["bookKey", "kind", "name", "recipeKey", "shortDescription"],
            recipe.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("recipe", recipe.GetProperty("kind").GetString());
        Assert.Equal("key-20", recipe.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", recipe.GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", recipe.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", recipe.GetProperty("shortDescription").GetString());
        Assert.False(recipe.TryGetProperty("version", out _));

        JsonElement book = items[1];
        Assert.Equal(
            ["bookKey", "kind", "name", "shortDescription"],
            book.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("book", book.GetProperty("kind").GetString());
        Assert.Equal("key-10", book.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", book.GetProperty("name").GetString());
        Assert.Equal("Book description", book.GetProperty("shortDescription").GetString());

        JsonElement secondRecipe = items[2];
        Assert.Equal("recipe", secondRecipe.GetProperty("kind").GetString());
        Assert.Equal("key-21", secondRecipe.GetProperty("recipeKey").GetString());
        Assert.Equal("key-11", secondRecipe.GetProperty("bookKey").GetString());

        IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)> calls = getCalls();
        Assert.Single(calls);
        Assert.Equal(1, calls[0].UserId);
        Assert.Equal("soup", calls[0].Args.SearchString);
        Assert.Equal(11, calls[0].Args.Limit);
        Assert.Equal(0, calls[0].Args.Offset);
        Assert.Null(calls[0].Args.BookIds);
        Assert.Null(calls[0].Args.DocumentKinds);
        Assert.Equal(1000, calls[0].Args.MaxBooks);
    }

    [Fact]
    public async Task SearchLibraryAsync_FiltersAndLimit_PassesFiltersAndReturnsNextOffset()
    {
        IUsersService usersService = CreateAliceUsersService();
        SearchResultDao searchResult = CreateMixedResult();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(searchResult)],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["bookKeys"] = TwoBookKeys,
                ["kinds"] = BookAndRecipeKinds,
                ["limit"] = 1,
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal("recipe", item.GetProperty("kind").GetString());
        Assert.Equal("key-20", item.GetProperty("recipeKey").GetString());
        Assert.Equal(1, structured.GetProperty("nextOffset").GetInt32());

        IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)> calls = getCalls();
        Assert.Single(calls);
        SearchIndexAsyncArgs args = calls[0].Args;
        Assert.Equal(["book", "recipe"], args.DocumentKinds!.Select(KindText).ToArray());
        Assert.Equal([10, 11], args.BookIds!.ToArray());
        Assert.Equal(2, args.Limit);
    }

    [Fact]
    public async Task SearchLibraryAsync_EmptyResults_ReturnsEmptyPageWithoutNextOffset()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(new SearchResultDao())],
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = new string('a', 100) }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Empty(structured.GetProperty("items").EnumerateArray());
        Assert.False(structured.TryGetProperty("nextOffset", out _));
    }

    [Fact]
    public async Task SearchLibraryAsync_SearchDisabled_ReturnsSearchUnavailable()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new FeatureNotEnabledResult()],
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup" }
        );

        AssertError(result, McpToolException.SearchUnavailableCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(
            ["list_recipes", "list_books"],
            details
                .GetProperty("suggestedTools")
                .EnumerateArray()
                .Select(item => item.GetString()!)
                .ToArray()
        );
        Assert.Contains(
            "list_recipes",
            GetStructured(result).GetProperty("error").GetProperty("message").GetString(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "list_books",
            GetStructured(result).GetProperty("error").GetProperty("message").GetString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task SearchLibraryAsync_BookFilterNotFound_ReturnsGenericNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new BookNotFoundResult(10)],
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["bookKeys"] = SingleBookKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
        JsonElement error = GetStructured(result).GetProperty("error");
        Assert.False(error.TryGetProperty("details", out _));
        Assert.DoesNotContain("10", error.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("key-10", error.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    [InlineData("key--1")]
    public async Task SearchLibraryAsync_InvalidBookKey_ReturnsNotFoundWithoutSearching(
        string bookKey
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["bookKeys"] = new[] { bookKey } }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_EmptyBookKeys_ReturnsValidationErrorWithoutSearching()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["bookKeys"] = Array.Empty<string>(),
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("bookKeys", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_TooManyBookKeys_ReturnsValidationErrorWithoutSearching()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["bookKeys"] = Enumerable.Repeat("key-10", 101).ToArray(),
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("bookKeys", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" \t ")]
    public async Task SearchLibraryAsync_BlankQuery_ReturnsValidationErrorWithoutSearching(
        string query
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = query }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("query", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_NullQuery_ReturnsValidationErrorWithoutSearching()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = null }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("query", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_MissingQuery_ReturnsValidationErrorWithoutSearching()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_OverlongQuery_ReturnsValidationErrorWithoutSearching()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = new string('a', 101) }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("query", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task SearchLibraryAsync_InvalidLimit_ReturnsValidationErrorWithoutSearching(
        int limit
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["limit"] = limit }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("limit", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("")]
    [InlineData("other")]
    [InlineData("recipe,recipe")]
    [InlineData("recipe,book,recipe")]
    public async Task SearchLibraryAsync_InvalidKinds_ReturnsValidationErrorWithoutSearching(
        string kindsText
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");
        string[] kinds =
            kindsText.Length == 0
                ? []
                : kindsText.Split(',', StringSplitOptions.RemoveEmptyEntries);

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["kinds"] = kinds }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("kinds", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_WithOffset_ReturnsNextPageAndNextOffset()
    {
        IUsersService usersService = CreateAliceUsersService();
        SearchResultDao firstPage = CreateMixedResult();
        SearchResultDao secondPage = new()
        {
            Hits = [new SearchIdPointer(RecipeBookSearchIndexDocumentKind.RecipeBook, 10)],
            RecipeBooks =
            [
                new RecipeBookConciseDao
                {
                    Id = 10,
                    Name = "Alice's Book",
                    ShortDescription = "Book description",
                },
            ],
        };
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [
                new SuccessResult<SearchResultDao>(firstPage),
                new SuccessResult<SearchResultDao>(secondPage),
            ],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult firstResult = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["limit"] = 1 }
        );
        int nextOffset = GetStructured(firstResult).GetProperty("nextOffset").GetInt32();

        CallToolResult secondResult = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["limit"] = 1,
                ["offset"] = nextOffset,
            }
        );

        Assert.NotEqual(true, secondResult.IsError);
        JsonElement structured = GetStructured(secondResult);
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal("book", item.GetProperty("kind").GetString());
        Assert.Equal("key-10", item.GetProperty("bookKey").GetString());
        Assert.False(structured.TryGetProperty("nextOffset", out _));
        IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)> calls = getCalls();
        Assert.Equal(2, calls.Count);
        Assert.Equal(0, calls[0].Args.Offset);
        Assert.Equal(1, calls[1].Args.Offset);
        Assert.Equal(2, calls[1].Args.Limit);
    }

    [Fact]
    public async Task SearchLibraryAsync_WithOffsetAndChangedParameters_SearchesAtOffset()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(CreateMixedResult())],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "stew",
                ["kinds"] = BookAndRecipeKinds,
                ["limit"] = 1,
                ["offset"] = 5,
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(6, GetStructured(result).GetProperty("nextOffset").GetInt32());
        IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)> calls = getCalls();
        SearchIndexAsyncArgs args = Assert.Single(calls).Args;
        Assert.Equal("stew", args.SearchString);
        Assert.Equal(["book", "recipe"], args.DocumentKinds!.Select(KindText).ToArray());
        Assert.Equal(5, args.Offset);
        Assert.Equal(2, args.Limit);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    [InlineData(1001)]
    [InlineData(int.MaxValue)]
    public async Task SearchLibraryAsync_OffsetOutOfRange_ReturnsValidationErrorWithoutSearching(
        int offset
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["offset"] = offset }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("offset", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_NextPageReachesMaxOffset_ReturnsNextOffsetAtMax()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(CreateMixedResult())],
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["limit"] = 1,
                ["offset"] = SearchIndexAsyncArgs.MaxOffset - 1,
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(
            SearchIndexAsyncArgs.MaxOffset,
            GetStructured(result).GetProperty("nextOffset").GetInt32()
        );
    }

    [Fact]
    public async Task SearchLibraryAsync_AtMaxOffsetWithMoreHits_OmitsNextOffset()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(CreateMixedResult())],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["limit"] = 1,
                ["offset"] = SearchIndexAsyncArgs.MaxOffset,
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.False(structured.TryGetProperty("nextOffset", out _));
        SearchIndexAsyncArgs args = Assert.Single(getCalls()).Args;
        Assert.Equal(SearchIndexAsyncArgs.MaxOffset, args.Offset);
    }

    [Fact]
    public async Task SearchLibraryAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            BookNotFoundResult,
            ValidationFailureResult,
            FeatureNotEnabledResult,
            SuccessResult<SearchResultDao>
        > invalid = new ValidationFailureResult(
            new Dictionary<string, string[]> { ["SearchString"] = ["Search string is invalid."] }
        );
        ISearchIndexFacade searchIndexFacade = A.Fake<ISearchIndexFacade>();
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("searchString", details.GetProperty("field").GetString());
        Assert.Equal("Search string is invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task SearchLibraryAsync_NoAccounts_ReturnsAccountRequiredWithoutSearching()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task SearchLibraryAsync_ExplicitAccount_SearchesThatAccount()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult, ForbiddenResult> allowed =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 2,
                    DisplayName = "Alice Work",
                    ConcurrencyTag = "v2",
                }
            );
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 2, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(allowed));
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            [new SuccessResult<SearchResultDao>(new SearchResultDao())],
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["account"] = "key-2" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(2, Assert.Single(getCalls()).UserId);
    }

    [Theory]
    [InlineData(Scopes.BooksWrite)]
    [InlineData(Scopes.UsersRead)]
    public async Task SearchLibraryAsync_WithoutBooksReadScope_ReturnsUnknownTool(string scope)
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [scope],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task SearchLibraryAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade([], out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            searchIndexFacade: searchIndexFacade
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?> { ["query"] = "soup", ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    private static SearchResultDao CreateMixedResult() =>
        new()
        {
            Hits =
            [
                new SearchIdPointer(RecipeBookSearchIndexDocumentKind.Recipe, 20),
                new SearchIdPointer(RecipeBookSearchIndexDocumentKind.RecipeBook, 10),
                new SearchIdPointer(RecipeBookSearchIndexDocumentKind.Recipe, 21),
            ],
            Recipes =
            [
                CreateEntry(
                    id: 20,
                    bookId: 10,
                    name: "Tomato Soup",
                    shortDescription: "Warm and comforting"
                ),
                CreateEntry(
                    id: 21,
                    bookId: 11,
                    name: "Red Soup",
                    shortDescription: "Bright and sweet"
                ),
            ],
            RecipeBooks =
            [
                new RecipeBookConciseDao
                {
                    Id = 10,
                    Name = "Alice's Book",
                    ShortDescription = "Book description",
                },
            ],
        };

    private static string KindText(RecipeBookSearchIndexDocumentKind kind) =>
        kind switch
        {
            RecipeBookSearchIndexDocumentKind.Recipe => "recipe",
            RecipeBookSearchIndexDocumentKind.RecipeBook => "book",
            _ => throw new InvalidOperationException("Unexpected kind."),
        };

    private static ISearchIndexFacade CreateSearchIndexFacade(
        IEnumerable<
            DatabaseResultVariant<
                BookNotFoundResult,
                ValidationFailureResult,
                FeatureNotEnabledResult,
                SuccessResult<SearchResultDao>
            >
        > results,
        out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
    )
    {
        Queue<
            DatabaseResultVariant<
                BookNotFoundResult,
                ValidationFailureResult,
                FeatureNotEnabledResult,
                SuccessResult<SearchResultDao>
            >
        > queue = new(results);
        List<(long UserId, SearchIndexAsyncArgs Args)> calls = [];
        ISearchIndexFacade searchIndexFacade = A.Fake<ISearchIndexFacade>();
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                long userId = call.GetArgument<long>(0);
                SearchIndexAsyncArgs args =
                    call.GetArgument<SearchIndexAsyncArgs>(1)
                    ?? throw new InvalidOperationException("Expected search arguments.");
                calls.Add((userId, args));
                if (queue.Count == 0)
                {
                    throw new InvalidOperationException("No search result configured.");
                }

                return Task.FromResult(queue.Dequeue());
            });
        getCalls = () => calls;
        return searchIndexFacade;
    }
}
