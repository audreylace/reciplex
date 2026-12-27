using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using Reciplex.Server.SearchExporter;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using static Tests.Reciplex.Server.Mcp.Tools.RecipeTestData;
using SearchIndexResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.BookNotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult,
    Reciplex.Server.Database.Results.FeatureNotEnabledResult,
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.SearchExporter.SearchResultDao>
>;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class DiscoveryToolsTests
{
    private static readonly string[] TwoBookKeys = ["key-10", "key-11"];
    private static readonly string[] BookAndRecipeKinds = ["book", "recipe"];
    private static readonly string[] SingleBookKey = ["key-10"];

    [Fact]
    public async Task SearchLibraryAsync_MixedResults_ReturnsUnifiedItemsInRelevanceOrder()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(CreateMixedResult()),
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new { query = "soup" },
            searchIndexFacade: searchIndexFacade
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
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(CreateMixedResult()),
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new Dictionary<string, object?>
            {
                ["query"] = "soup",
                ["bookKeys"] = TwoBookKeys,
                ["kinds"] = BookAndRecipeKinds,
                ["limit"] = 1,
            },
            searchIndexFacade: searchIndexFacade
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal("key-20", item.GetProperty("recipeKey").GetString());
        Assert.Equal(1, structured.GetProperty("nextOffset").GetInt32());

        SearchIndexAsyncArgs args = Assert.Single(getCalls()).Args;
        Assert.Equal(["book", "recipe"], args.DocumentKinds!.Select(KindText).ToArray());
        Assert.Equal([10, 11], args.BookIds!.ToArray());
        Assert.Equal(2, args.Limit);
    }

    [Fact]
    public async Task SearchLibraryAsync_SearchDisabled_ReturnsSearchUnavailable()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new FeatureNotEnabledResult(),
            out _
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new { query = "soup" },
            searchIndexFacade: searchIndexFacade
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
    }

    [Fact]
    public async Task SearchLibraryAsync_BookFilterNotFound_ReturnsGenericNotFound()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new BookNotFoundResult(10),
            out _
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new { query = "soup", bookKeys = SingleBookKey },
            searchIndexFacade: searchIndexFacade
        );

        AssertError(result, McpToolException.NotFoundCode);
        JsonElement error = GetStructured(result).GetProperty("error");
        Assert.False(error.TryGetProperty("details", out _));
        Assert.DoesNotContain("10", error.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("key-10", error.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("blank_query", "validation_error", "query")]
    [InlineData("overlong_query", "validation_error", "query")]
    [InlineData("missing_query", "validation_error", "arguments")]
    [InlineData("empty_book_keys", "validation_error", "bookKeys")]
    [InlineData("too_many_book_keys", "validation_error", "bookKeys")]
    [InlineData("invalid_book_key", "not_found", null)]
    [InlineData("empty_kinds", "validation_error", "kinds")]
    [InlineData("invalid_kind", "validation_error", "kinds")]
    [InlineData("duplicate_kinds", "validation_error", "kinds")]
    [InlineData("invalid_limit", "validation_error", "limit")]
    [InlineData("invalid_offset", "validation_error", "offset")]
    [InlineData("unknown_argument", "validation_error", "extra")]
    public async Task SearchLibraryAsync_InvalidInput_ReturnsErrorWithoutSearching(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = scenario switch
        {
            "blank_query" => new() { ["query"] = " " },
            "overlong_query" => new() { ["query"] = new string('a', 101) },
            "missing_query" => new(),
            "empty_book_keys" => new() { ["query"] = "soup", ["bookKeys"] = Array.Empty<string>() },
            "too_many_book_keys" => new()
            {
                ["query"] = "soup",
                ["bookKeys"] = Enumerable.Repeat("key-10", 101).ToArray(),
            },
            "invalid_book_key" => new() { ["query"] = "soup", ["bookKeys"] = new[] { "key--1" } },
            "empty_kinds" => new() { ["query"] = "soup", ["kinds"] = Array.Empty<string>() },
            "invalid_kind" => new() { ["query"] = "soup", ["kinds"] = new[] { "other" } },
            "duplicate_kinds" => new()
            {
                ["query"] = "soup",
                ["kinds"] = new[] { "recipe", "recipe" },
            },
            "invalid_limit" => new() { ["query"] = "soup", ["limit"] = 101 },
            "invalid_offset" => new() { ["query"] = "soup", ["offset"] = 1001 },
            "unknown_argument" => new() { ["query"] = "soup", ["extra"] = true },
            _ => throw new InvalidOperationException(),
        };
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(new SearchResultDao()),
            out _
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            arguments,
            searchIndexFacade: searchIndexFacade
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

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
    [InlineData(0, 1)]
    [InlineData(SearchIndexAsyncArgs.MaxOffset - 1, SearchIndexAsyncArgs.MaxOffset)]
    [InlineData(SearchIndexAsyncArgs.MaxOffset, null)]
    public async Task SearchLibraryAsync_Paging_ReturnsNextOffsetWithinBounds(
        int offset,
        int? expectedNextOffset
    )
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(CreateMixedResult()),
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new
            {
                query = "soup",
                limit = 1,
                offset,
            },
            searchIndexFacade: searchIndexFacade
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        if (expectedNextOffset is int expected)
        {
            Assert.Equal(expected, structured.GetProperty("nextOffset").GetInt32());
        }
        else
        {
            Assert.False(structured.TryGetProperty("nextOffset", out _));
        }

        SearchIndexAsyncArgs args = Assert.Single(getCalls()).Args;
        Assert.Equal(offset, args.Offset);
        Assert.Equal(2, args.Limit);
    }

    [Fact]
    public async Task SearchLibraryAsync_DomainValidationFailure_ReturnsValidationError()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new ValidationFailureResult(
                new Dictionary<string, string[]>
                {
                    ["SearchString"] = ["Search string is invalid."],
                }
            ),
            out _
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new { query = "soup" },
            searchIndexFacade: searchIndexFacade
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("searchString", details.GetProperty("field").GetString());
        Assert.Equal("Search string is invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task SearchLibraryAsync_ExplicitAccount_SearchesThatAccount()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(new SearchResultDao()),
            out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
        );

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            new { query = "soup", account = "key-2" },
            usersService: CreateExplicitAccountUsersService(),
            searchIndexFacade: searchIndexFacade
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(2, Assert.Single(getCalls()).UserId);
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
        SearchIndexResult result,
        out Func<IReadOnlyList<(long UserId, SearchIndexAsyncArgs Args)>> getCalls
    )
    {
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
                calls.Add((call.GetArgument<long>(0), call.GetArgument<SearchIndexAsyncArgs>(1)!));
                return Task.FromResult(result);
            });
        getCalls = () => calls;
        return searchIndexFacade;
    }
}
