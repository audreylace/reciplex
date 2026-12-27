using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;
using Reciplex.Server.SearchExporter;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for searching recipes and books accessible to the resolved account.
/// </summary>
/// <param name="searchIndexFacade">the search domain facade</param>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class DiscoveryTools(
    ISearchIndexFacade searchIndexFacade,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver
)
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The tool name for searching recipes and books.
        /// </summary>
        public const string SearchLibrary = "search_library";
    }

    /// <summary>
    /// The default page size when the caller omits the limit.
    /// </summary>
    private const int DefaultLimit = 10;

    /// <summary>
    /// Searches recipes and books by relevance.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="query">the non-blank search query</param>
    /// <param name="bookKeys">optional book keys restricting the search</param>
    /// <param name="kinds">optional result kinds restricting the search</param>
    /// <param name="limit">page size from 1 to 100, default 10</param>
    /// <param name="offset">search offset for the next page, default 0</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the search result page</returns>
    [McpServerTool(
        Name = ToolNames.SearchLibrary,
        Title = "Search library",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Discovery)]
    [Description(
        "Search recipes and books by relevance, returning unified typed items and a next offset."
    )]
    public async Task<SearchResultPage> SearchLibraryAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Search query (1-100 characters, non-blank).")] string query,
        [Description("Optional book keys (1-100) to restrict the search.")]
            string[]? bookKeys = null,
        [Description("Optional result kinds: recipe, book, or both; defaults to both.")]
            string[]? kinds = null,
        [Description("Page size from 1 to 100; defaults to 10.")] int? limit = DefaultLimit,
        [Description("Search offset for the next page; defaults to 0.")] int? offset = 0,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "query",
            "bookKeys",
            "kinds",
            "limit",
            "offset",
            "account"
        );
        SearchLibraryArgs searchArgs = new()
        {
            Query = query ?? string.Empty,
            BookKeys = bookKeys,
            Kinds = kinds,
            Limit = limit ?? DefaultLimit,
            Offset = offset ?? 0,
        };
        McpArgumentValidator.ThrowFirstErrorIfInvalid(
            await new SearchLibraryArgsValidator().ValidateAsync(searchArgs, cancellationToken)
        );

        List<long>? bookIds = null;
        if (searchArgs.BookKeys is not null)
        {
            bookIds = [];
            foreach (string bookKey in searchArgs.BookKeys)
            {
                if (
                    string.IsNullOrWhiteSpace(bookKey)
                    || stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId
                )
                {
                    throw McpToolException.NotFound("Book was not found.");
                }

                bookIds.Add(bookId);
            }
        }

        List<RecipeBookSearchIndexDocumentKind>? documentKinds = null;
        if (searchArgs.Kinds is not null)
        {
            documentKinds = [];
            foreach (string kind in searchArgs.Kinds)
            {
                documentKinds.Add(
                    kind switch
                    {
                        "recipe" => RecipeBookSearchIndexDocumentKind.Recipe,
                        "book" => RecipeBookSearchIndexDocumentKind.RecipeBook,
                        _ => throw new InvalidOperationException("Unexpected search result kind."),
                    }
                );
            }
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            BookNotFoundResult,
            ValidationFailureResult,
            FeatureNotEnabledResult,
            SuccessResult<SearchResultDao>
        > result = await searchIndexFacade.SearchAsync(
            resolvedAccount.UserId,
            new SearchIndexAsyncArgs
            {
                SearchString = searchArgs.Query,
                Limit = searchArgs.Limit + 1,
                Offset = searchArgs.Offset,
                BookIds = bookIds,
                DocumentKinds = documentKinds,
            },
            cancellationToken
        );

        return result.Result switch
        {
            SuccessResult<SearchResultDao> success => MapPage(
                success.Value,
                searchArgs.Limit,
                searchArgs.Offset
            ),
            BookNotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            FeatureNotEnabledResult => throw McpToolException.SearchUnavailable(),
            _ => throw new InvalidOperationException("Unexpected search library result."),
        };
    }

    /// <summary>
    /// Builds a search result page and its next offset.
    /// </summary>
    /// <param name="searchResult">the search domain result</param>
    /// <param name="limit">the requested page size</param>
    /// <param name="offset">the current search offset</param>
    /// <returns>the search result page</returns>
    private SearchResultPage MapPage(SearchResultDao searchResult, int limit, int offset)
    {
        bool hasMore = searchResult.Hits.Count > limit;
        IReadOnlyList<SearchResultItem> items = MapSearchResult(searchResult, limit);
        int nextOffset = offset + limit;
        return new SearchResultPage
        {
            Items = items,
            NextOffset =
                hasMore && nextOffset <= SearchIndexAsyncArgs.MaxOffset ? nextOffset : null,
        };
    }

    /// <summary>
    /// Maps ordered search hits to unified result items.
    /// </summary>
    /// <param name="result">the search domain result</param>
    /// <param name="maxItems">the maximum number of hits to map</param>
    /// <returns>the mapped items in relevance order</returns>
    private List<SearchResultItem> MapSearchResult(SearchResultDao result, int maxItems)
    {
        Dictionary<long, RecipeListEntryDao> recipes = [];
        foreach (RecipeListEntryDao recipe in result.Recipes)
        {
            recipes[recipe.Id] = recipe;
        }

        Dictionary<long, RecipeBookConciseDao> books = [];
        foreach (RecipeBookConciseDao book in result.RecipeBooks)
        {
            books[book.Id] = book;
        }

        List<SearchResultItem> items = [];
        foreach (SearchIdPointer hit in result.Hits.Take(maxItems))
        {
            switch (hit.Kind)
            {
                case RecipeBookSearchIndexDocumentKind.Recipe:
                    if (!recipes.TryGetValue(hit.Id, out RecipeListEntryDao? recipe))
                    {
                        throw new InvalidOperationException(
                            "Search result recipe lookup is missing."
                        );
                    }

                    items.Add(
                        new RecipeSearchResultItem
                        {
                            RecipeKey = stringIdProvider.AsString(recipe.Id),
                            BookKey = stringIdProvider.AsString(recipe.BookId),
                            Name = recipe.Name,
                            ShortDescription = recipe.ShortDescription,
                        }
                    );
                    break;
                case RecipeBookSearchIndexDocumentKind.RecipeBook:
                    if (!books.TryGetValue(hit.Id, out RecipeBookConciseDao? book))
                    {
                        throw new InvalidOperationException(
                            "Search result book lookup is missing."
                        );
                    }

                    items.Add(
                        new BookSearchResultItem
                        {
                            BookKey = stringIdProvider.AsString(book.Id),
                            Name = book.Name,
                            ShortDescription = book.ShortDescription,
                        }
                    );
                    break;
                default:
                    throw new InvalidOperationException("Unexpected search result kind.");
            }
        }

        return items;
    }
}
