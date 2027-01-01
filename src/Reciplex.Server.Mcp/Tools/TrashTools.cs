using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NodaTime;
using NodaTime.Text;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for browsing, restoring, and permanently deleting trashed recipes and recipe books.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class TrashTools(
    IRecipesService recipesService,
    IRecipeBooksService recipeBooksService,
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
        /// The tool name for listing trashed recipes.
        /// </summary>
        public const string ListTrashedRecipes = "list_trashed_recipes";

        /// <summary>
        /// The tool name for getting a trashed recipe's full details.
        /// </summary>
        public const string GetTrashedRecipe = "get_trashed_recipe";

        /// <summary>
        /// The tool name for listing trashed recipe books.
        /// </summary>
        public const string ListTrashedBooks = "list_trashed_books";

        /// <summary>
        /// The tool name for listing the recipes in a trashed book.
        /// </summary>
        public const string ListTrashedBookRecipes = "list_trashed_book_recipes";

        /// <summary>
        /// The tool name for restoring a trashed recipe.
        /// </summary>
        public const string RestoreRecipe = "restore_recipe";

        /// <summary>
        /// The tool name for restoring a trashed recipe book.
        /// </summary>
        public const string RestoreBook = "restore_book";

        /// <summary>
        /// The tool name for permanently deleting a trashed recipe.
        /// </summary>
        public const string PermanentlyDeleteRecipe = "permanently_delete_recipe";

        /// <summary>
        /// The tool name for permanently deleting a trashed recipe book.
        /// </summary>
        public const string PermanentlyDeleteBook = "permanently_delete_book";
    }

    /// <summary>
    /// Lists individually trashed recipes in active books, oldest first.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned recipe key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the trashed recipe page</returns>
    [McpServerTool(
        Name = ToolNames.ListTrashedRecipes,
        Title = "List trashed recipes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.TrashRead)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "List individually trashed recipes in active books, oldest first, with trash time, purge deadline, and versions."
    )]
    public async Task<Page<TrashedRecipe>> ListTrashedRecipesAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Page size from 1 to 100; defaults to 25.")]
            int? limit = McpArgumentValidator.DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "limit", "cursor", "account");
        (int effectiveLimit, long? afterId) = McpArgumentValidator.ParsePage(
            stringIdProvider,
            limit,
            cursor
        );

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            ValidationFailureResult
        > result = await recipesService.ListTrashedRecipesAsync(
            resolvedAccount.UserId,
            new ListRecipesArgs
            {
                AfterRecipeId = afterId,
                ResultOrder = RecordOrdering.ByIdIncreasing,
                ResultCount = effectiveLimit + 1,
            },
            cancellationToken
        );

        switch (result.Result)
        {
            case SuccessResult<List<TrashedRecipeDao>> success:
                bool hasMore = success.Value.Count > effectiveLimit;
                List<TrashedRecipe> items =
                [
                    .. success.Value.Take(effectiveLimit).Select(MapTrashedRecipe),
                ];
                return new Page<TrashedRecipe>
                {
                    Items = items,
                    NextCursor = hasMore ? items[^1].RecipeKey : null,
                };
            case ValidationFailureResult failure:
                throw McpArgumentValidator.ToValidationException(failure);
            default:
                throw new InvalidOperationException("Unexpected list trashed recipes result.");
        }
    }

    /// <summary>
    /// Lists trashed recipe books owned by the resolved account, oldest first.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned book key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the trashed book page</returns>
    [McpServerTool(
        Name = ToolNames.ListTrashedBooks,
        Title = "List trashed books",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.TrashRead)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "List trashed recipe books owned by the resolved account, oldest first, with recipe counts, trash times, purge deadlines, and versions."
    )]
    public async Task<Page<TrashedBook>> ListTrashedBooksAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Page size from 1 to 100; defaults to 25.")]
            int? limit = McpArgumentValidator.DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "limit", "cursor", "account");
        (int effectiveLimit, long? afterId) = McpArgumentValidator.ParsePage(
            stringIdProvider,
            limit,
            cursor
        );

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeBookDao>>,
            ValidationFailureResult
        > result = await recipeBooksService.ListTrashedRecipeBooksAsync(
            resolvedAccount.UserId,
            new ListRecipeBooksArgs
            {
                AfterBookKey = afterId,
                ResultOrder = RecordOrdering.ByIdIncreasing,
                ResultCount = effectiveLimit + 1,
            },
            cancellationToken
        );

        switch (result.Result)
        {
            case SuccessResult<List<TrashedRecipeBookDao>> success:
                bool hasMore = success.Value.Count > effectiveLimit;
                List<TrashedBook> items =
                [
                    .. success.Value.Take(effectiveLimit).Select(MapTrashedBook),
                ];
                return new Page<TrashedBook>
                {
                    Items = items,
                    NextCursor = hasMore ? items[^1].BookKey : null,
                };
            case ValidationFailureResult failure:
                throw McpArgumentValidator.ToValidationException(failure);
            default:
                throw new InvalidOperationException("Unexpected list trashed books result.");
        }
    }

    /// <summary>
    /// Lists the recipes inside one trashed recipe book owned by the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque key of the trashed book</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned recipe key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the trashed book recipe page</returns>
    [McpServerTool(
        Name = ToolNames.ListTrashedBookRecipes,
        Title = "List trashed book recipes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.TrashRead)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "List the recipes inside one trashed recipe book owned by the resolved account, with individual trash flags, effective purge deadlines, and versions."
    )]
    public async Task<Page<TrashedBookRecipe>> ListTrashedBookRecipesAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque key of the trashed book.")] string bookKey,
        [Description("Page size from 1 to 100; defaults to 25.")]
            int? limit = McpArgumentValidator.DefaultLimit,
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
        (int effectiveLimit, long? afterId) = McpArgumentValidator.ParsePage(
            stringIdProvider,
            limit,
            cursor
        );
        long bookId = McpArgumentValidator.DecodeRequiredBookId(stringIdProvider, bookKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            NotFoundResult,
            ValidationFailureResult
        > result = await recipesService.ListRecipesInTrashedBookAsync(
            resolvedAccount.UserId,
            bookId,
            new ListRecipesArgs
            {
                AfterRecipeId = afterId,
                ResultOrder = RecordOrdering.ByIdIncreasing,
                ResultCount = effectiveLimit + 1,
            },
            cancellationToken
        );

        switch (result.Result)
        {
            case SuccessResult<List<TrashedRecipeDao>> success:
                bool hasMore = success.Value.Count > effectiveLimit;
                List<TrashedBookRecipe> items =
                [
                    .. success.Value.Take(effectiveLimit).Select(MapTrashedBookRecipe),
                ];
                return new Page<TrashedBookRecipe>
                {
                    Items = items,
                    NextCursor = hasMore ? items[^1].RecipeKey : null,
                };
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            case ValidationFailureResult failure:
                throw McpArgumentValidator.ToValidationException(failure);
            default:
                throw new InvalidOperationException("Unexpected list trashed book recipes result.");
        }
    }

    /// <summary>
    /// Gets the full details of a trashed recipe visible to the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the trashed recipe details</returns>
    [McpServerTool(
        Name = ToolNames.GetTrashedRecipe,
        Title = "Get trashed recipe",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.TrashRead)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "Get a trashed recipe's full details, including markdown details, book context, trash state, and purge deadline."
    )]
    public async Task<TrashedRecipeDetail> GetTrashedRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "recipeKey", "account");
        long recipeId = McpArgumentValidator.DecodeRequiredRecipeId(stringIdProvider, recipeKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<TrashedRecipeDetailDao>, NotFoundResult> result =
            await recipesService.GetTrashedRecipeAsync(
                resolvedAccount.UserId,
                recipeId,
                cancellationToken
            );

        return result.Result switch
        {
            SuccessResult<TrashedRecipeDetailDao> success => MapTrashedRecipeDetail(success.Value),
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            _ => throw new InvalidOperationException("Unexpected get trashed recipe result."),
        };
    }

    /// <summary>
    /// Restores an individually trashed recipe under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="version">the observed recipe version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.RestoreRecipe,
        Title = "Restore recipe",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.TrashRead, Scopes.TrashRestore)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description("Restore a trashed recipe under its observed version; undo a delete_recipe call.")]
    public async Task RestoreRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Observed recipe version.")] string version,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "recipeKey", "version", "account");
        VersionValidator.ValidateOrThrow(version);
        long recipeId = McpArgumentValidator.DecodeRequiredRecipeId(stringIdProvider, recipeKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > restoreResult = await recipesService.RestoreRecipeAsync(
            recipeId,
            resolvedAccount.UserId,
            version,
            cancellationToken
        );

        switch (restoreResult.Result)
        {
            case EmptySuccessResult:
                return;
            case NotFoundResult:
                throw McpToolException.NotFound("Recipe was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden(
                    "You do not have permission to restore this recipe."
                );
            case ConflictResult conflict:
                throw MapConflict("recipe", recipeKey, conflict);
            default:
                throw new InvalidOperationException("Unexpected restore recipe result.");
        }
    }

    /// <summary>
    /// Restores a trashed recipe book under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.RestoreBook,
        Title = "Restore book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.TrashRead, Scopes.TrashRestore)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "Restore a trashed recipe book under its observed version; undo a delete_book call."
    )]
    public async Task RestoreBookAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Observed book version.")] string version,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "version", "account");
        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredBookId(stringIdProvider, bookKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > restoreResult = await recipeBooksService.RestoreRecipeBookAsync(
            bookId,
            resolvedAccount.UserId,
            version,
            cancellationToken
        );

        switch (restoreResult.Result)
        {
            case EmptySuccessResult:
                return;
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden(
                    "You do not have permission to restore this book."
                );
            case ConflictResult conflict:
                throw MapConflict("book", bookKey, conflict);
            default:
                throw new InvalidOperationException("Unexpected restore book result.");
        }
    }

    /// <summary>
    /// Permanently deletes an individually trashed recipe under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="version">the observed recipe version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.PermanentlyDeleteRecipe,
        Title = "Permanently delete recipe",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.TrashRead, Scopes.TrashPurge)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "Permanently delete a trashed recipe under its observed version (requires trash:purge); this cannot be undone."
    )]
    public async Task PermanentlyDeleteRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Observed recipe version.")] string version,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "recipeKey", "version", "account");
        VersionValidator.ValidateOrThrow(version);
        long recipeId = McpArgumentValidator.DecodeRequiredRecipeId(stringIdProvider, recipeKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > deleteResult = await recipesService.PermanentlyDeleteRecipeAsync(
            recipeId,
            resolvedAccount.UserId,
            version,
            cancellationToken
        );

        switch (deleteResult.Result)
        {
            case EmptySuccessResult:
                return;
            case NotFoundResult:
                throw McpToolException.NotFound("Recipe was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden(
                    "You do not have permission to permanently delete this recipe."
                );
            case ConflictResult conflict:
                throw MapConflict("recipe", recipeKey, conflict);
            default:
                throw new InvalidOperationException("Unexpected permanently delete recipe result.");
        }
    }

    /// <summary>
    /// Permanently deletes a trashed recipe book under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.PermanentlyDeleteBook,
        Title = "Permanently delete book",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.TrashRead, Scopes.TrashPurge)]
    [McpToolCategory(Category = McpToolCategories.Trash)]
    [Description(
        "Permanently delete a trashed recipe book and its recipes under the observed book version (requires trash:purge); this cannot be undone."
    )]
    public async Task PermanentlyDeleteBookAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Observed book version.")] string version,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "version", "account");
        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredBookId(stringIdProvider, bookKey);

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > deleteResult = await recipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
            bookId,
            resolvedAccount.UserId,
            version,
            cancellationToken
        );

        switch (deleteResult.Result)
        {
            case EmptySuccessResult:
                return;
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden(
                    "You do not have permission to permanently delete this book."
                );
            case ConflictResult conflict:
                throw MapConflict("book", bookKey, conflict);
            default:
                throw new InvalidOperationException("Unexpected permanently delete book result.");
        }
    }

    /// <summary>
    /// Maps a stale trash mutation to a version-conflict tool error.
    /// </summary>
    /// <param name="resource">the resource name used in conflict details</param>
    /// <param name="key">the opaque resource key</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <returns>the version-conflict exception</returns>
    private static McpToolException MapConflict(
        string resource,
        string key,
        ConflictResult conflict
    ) => McpToolException.VersionConflict(resource, key, conflict.CurrentConcurrencyTag);

    /// <summary>
    /// Maps an individually trashed recipe for the resolved account.
    /// </summary>
    /// <param name="recipe">the trashed recipe domain object</param>
    /// <returns>the MCP trashed recipe</returns>
    private TrashedRecipe MapTrashedRecipe(TrashedRecipeDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            BookName = recipe.BookName,
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            TrashedTime = FormatInstant(recipe.TrashedTime),
            PurgeAfter = FormatInstant(recipe.PurgeAfter),
            Version = recipe.Recipe.ConcurrencyTag,
        };

    /// <summary>
    /// Maps the full details of a trashed recipe for the resolved account.
    /// </summary>
    /// <param name="recipe">the trashed recipe details domain object</param>
    /// <returns>the MCP trashed recipe details</returns>
    private TrashedRecipeDetail MapTrashedRecipeDetail(TrashedRecipeDetailDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            BookName = recipe.BookName,
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            Details = recipe.Recipe.Details,
            BookTrashed = recipe.BookTrashed,
            IndividuallyTrashed = recipe.IndividuallyTrashed,
            Created = FormatInstant(recipe.Recipe.Created),
            LastModified = FormatInstant(recipe.Recipe.LastModified),
            TrashedTime = FormatInstant(recipe.TrashedTime),
            PurgeAfter = FormatInstant(recipe.PurgeAfter),
            Version = recipe.Recipe.ConcurrencyTag,
        };

    /// <summary>
    /// Maps a trashed recipe book for the resolved account.
    /// </summary>
    /// <param name="book">the trashed book domain object</param>
    /// <returns>the MCP trashed book</returns>
    private TrashedBook MapTrashedBook(TrashedRecipeBookDao book) =>
        new()
        {
            BookKey = stringIdProvider.AsString(book.Book.Id),
            Name = book.Book.Name,
            ShortDescription = book.Book.ShortDescription,
            TrashedTime = FormatInstant(book.TrashedTime),
            PurgeAfter = FormatInstant(book.PurgeAfter),
            RecipeCount = book.RecipeCount,
            Version = book.ConcurrencyTag,
        };

    /// <summary>
    /// Maps a recipe inside a trashed book for the resolved account.
    /// </summary>
    /// <param name="recipe">the trashed book recipe domain object</param>
    /// <returns>the MCP trashed book recipe</returns>
    private TrashedBookRecipe MapTrashedBookRecipe(TrashedRecipeDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            IndividuallyTrashed = recipe.IndividuallyTrashed,
            PurgeAfter = FormatInstant(recipe.PurgeAfter),
            Version = recipe.Recipe.ConcurrencyTag,
        };

    /// <summary>
    /// Formats an instant as an ISO 8601 UTC timestamp.
    /// </summary>
    /// <param name="instant">the instant to format</param>
    /// <returns>the formatted timestamp</returns>
    private static string FormatInstant(Instant instant) => InstantPattern.General.Format(instant);
}
