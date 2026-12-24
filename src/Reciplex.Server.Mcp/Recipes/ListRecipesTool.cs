using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// Lists recipes accessible to the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps recipe and book ids to opaque keys and cursors</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="recipeMapper">maps recipe list entries to MCP result shapes</param>
[McpServerToolType]
public sealed class ListRecipesTool(
    IRecipesService recipesService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpRecipeMapper recipeMapper
)
{
    /// <summary>
    /// The tool name for listing recipes.
    /// </summary>
    public const string ToolName = "list_recipes";

    /// <summary>
    /// The default page size when the caller omits the limit.
    /// </summary>
    private const int DefaultLimit = 25;

    /// <summary>
    /// The minimum allowed page size.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed page size.
    /// </summary>
    private const int MaxLimit = 100;

    /// <summary>
    /// Lists recipes from viewable books, oldest first.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the optional opaque book key to restrict results</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned recipe key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the recipe page</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "List recipes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description(
        "List recipes from viewable books, oldest first, optionally restricted to one book, with versions."
    )]
    public async Task<Page<RecipeSummary>> ListRecipesAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Optional opaque book key to restrict recipes to one book.")]
            string? bookKey = null,
        [Description("Page size from 1 to 100; defaults to 25.")] int? limit = DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "limit",
            "cursor",
            "account"
        );

        int effectiveLimit = limit ?? DefaultLimit;
        if (effectiveLimit is < MinLimit or > MaxLimit)
        {
            throw McpToolException.Validation(
                $"Limit must be between {MinLimit} and {MaxLimit}.",
                "limit"
            );
        }

        long? afterRecipeId = null;
        if (cursor is not null)
        {
            if (string.IsNullOrWhiteSpace(cursor))
            {
                throw McpToolException.Validation("Cursor must not be empty.", "cursor");
            }

            if (stringIdProvider.AsLong(cursor) is not long decodedRecipeId || decodedRecipeId < 0)
            {
                throw McpToolException.Validation("Cursor is invalid.", "cursor");
            }

            afterRecipeId = decodedRecipeId;
        }

        long? bookId = null;
        if (bookKey is not null)
        {
            if (stringIdProvider.AsLong(bookKey) is not long decodedBookId || decodedBookId < 0)
            {
                throw McpToolException.NotFound("Book was not found.");
            }

            bookId = decodedBookId;
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<List<RecipeListEntryDao>>, NotFoundResult> result =
            await recipesService.ListRecipesAsync(
                resolvedAccount.UserId,
                new ListRecipesArgs
                {
                    AfterRecipeId = afterRecipeId,
                    RecipeBookId = bookId,
                    ResultOrder = RecordOrdering.ByIdIncreasing,
                    ResultCount = effectiveLimit + 1,
                },
                cancellationToken
            );

        switch (result.Result)
        {
            case SuccessResult<List<RecipeListEntryDao>> success:
                bool hasMore = success.Value.Count > effectiveLimit;
                List<RecipeSummary> items =
                [
                    .. success
                        .Value.Take(effectiveLimit)
                        .Select(recipe => recipeMapper.MapSummary(recipe)),
                ];
                return new Page<RecipeSummary>
                {
                    Items = items,
                    NextCursor = hasMore ? items[^1].RecipeKey : null,
                };
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            default:
                throw new InvalidOperationException("Unexpected list recipes result.");
        }
    }
}
