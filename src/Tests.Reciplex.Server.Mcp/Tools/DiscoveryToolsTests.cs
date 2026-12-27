using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexDomain;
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

    [Fact]
    public async Task SearchLibraryAsync_MixedResults_ReturnsUnifiedItemsInRelevanceOrder()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(CreateMixedResult())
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
    }

    [Fact]
    public async Task SearchLibraryAsync_FiltersAndLimit_ReturnsLimitedPageWithNextOffset()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new SuccessResult<SearchResultDao>(CreateMixedResult())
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
    }

    [Fact]
    public async Task SearchLibraryAsync_SearchDisabled_ReturnsSearchUnavailable()
    {
        ISearchIndexFacade searchIndexFacade = CreateSearchIndexFacade(
            new FeatureNotEnabledResult()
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

    [Theory]
    [InlineData("blank_query", "validation_error", "query")]
    [InlineData("empty_book_keys", "validation_error", "bookKeys")]
    [InlineData("invalid_book_key", "not_found", null)]
    [InlineData("invalid_kind", "validation_error", "kinds")]
    [InlineData("invalid_limit", "validation_error", "limit")]
    [InlineData("unknown_argument", "validation_error", "extra")]
    public async Task SearchLibraryAsync_InvalidInput_ReturnsMappedError(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = scenario switch
        {
            "blank_query" => new() { ["query"] = " " },
            "empty_book_keys" => new() { ["query"] = "soup", ["bookKeys"] = Array.Empty<string>() },
            "invalid_book_key" => new() { ["query"] = "soup", ["bookKeys"] = new[] { "key--1" } },
            "invalid_kind" => new() { ["query"] = "soup", ["kinds"] = new[] { "other" } },
            "invalid_limit" => new() { ["query"] = "soup", ["limit"] = 101 },
            "unknown_argument" => new() { ["query"] = "soup", ["extra"] = true },
            _ => throw new InvalidOperationException(),
        };

        CallToolResult result = await CallToolAsync(
            [Scopes.BooksRead],
            DiscoveryTools.ToolNames.SearchLibrary,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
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
            new SuccessResult<SearchResultDao>(CreateMixedResult())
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

    private static ISearchIndexFacade CreateSearchIndexFacade(SearchIndexResult result)
    {
        ISearchIndexFacade searchIndexFacade = A.Fake<ISearchIndexFacade>();
        A.CallTo(() =>
                searchIndexFacade.SearchAsync(
                    A<long>._,
                    A<SearchIndexAsyncArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));
        return searchIndexFacade;
    }
}
