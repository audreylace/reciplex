using System.ComponentModel;
using System.Security.Claims;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for working with recipes for the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class RecipesTools(
    IRecipesService recipesService,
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
        /// The tool name for listing recipes.
        /// </summary>
        public const string ListRecipes = "list_recipes";

        /// <summary>
        /// The tool name for getting a recipe.
        /// </summary>
        public const string GetRecipe = "get_recipe";

        /// <summary>
        /// The tool name for creating a recipe.
        /// </summary>
        public const string CreateRecipe = "create_recipe";

        /// <summary>
        /// The tool name for updating a recipe.
        /// </summary>
        public const string UpdateRecipe = "update_recipe";

        /// <summary>
        /// The tool name for deleting a recipe.
        /// </summary>
        public const string DeleteRecipe = "delete_recipe";
    }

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
        Name = ToolNames.ListRecipes,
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

            if (stringIdProvider.AsNonNegativeLong(cursor) is not long decodedRecipeId)
            {
                throw McpToolException.Validation("Cursor is invalid.", "cursor");
            }

            afterRecipeId = decodedRecipeId;
        }

        long? bookId = null;
        if (bookKey is not null)
        {
            if (stringIdProvider.AsNonNegativeLong(bookKey) is not long decodedBookId)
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
                        .Select(recipe => MapRecipeSummary(recipe)),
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

    /// <summary>
    /// Gets a recipe accessible to the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the recipe</returns>
    [McpServerTool(
        Name = ToolNames.GetRecipe,
        Title = "Get recipe",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description("Get a recipe by key, including its details, version, permissions, and book.")]
    public async Task<RecipeView> GetRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "recipeKey", "account");
        long recipeId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            recipeKey,
            "recipeKey",
            "Recipe key",
            "Recipe was not found."
        );

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> result =
            await recipesService.GetRecipeAsync(
                recipeId,
                resolvedAccount.UserId,
                cancellationToken
            );

        return result.Result switch
        {
            SuccessResult<RecipeDao> success => MapRecipe(
                success.Value,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            _ => throw new InvalidOperationException("Unexpected get recipe result."),
        };
    }

    /// <summary>
    /// Creates a recipe in a book the resolved account can edit.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="name">the recipe name</param>
    /// <param name="shortDescription">the recipe short description</param>
    /// <param name="details">the recipe details in markdown</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the created recipe</returns>
    [McpServerTool(
        Name = ToolNames.CreateRecipe,
        Title = "Create recipe",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description(
        "Create a new recipe in a book the resolved account can edit. Call get_recipe_authoring_guide before writing recipe details."
    )]
    public async Task<RecipeView> CreateRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Recipe name (1-128 characters).")] string name,
        [Description("Recipe short description (0-256 characters).")] string shortDescription,
        [Description(
            "Recipe details in markdown (0-1048576 characters), using Reciplex ingredient and tool syntax where appropriate; call get_recipe_authoring_guide for syntax and examples."
        )]
            string details,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "name",
            "shortDescription",
            "details",
            "account"
        );
        CreateRecipeArgs createArgs = new()
        {
            Name = name,
            ShortDescription = shortDescription,
            Details = details,
        };
        ValidationResult validationResult = await new CreateRecipeArgsValidator().ValidateAsync(
            createArgs,
            cancellationToken
        );
        McpArgumentValidator.ThrowFirstErrorIfInvalid(validationResult);
        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult
        > result = await recipesService.CreateRecipeAsync(
            bookId,
            resolvedAccount.UserId,
            createArgs,
            cancellationToken
        );

        return result.Result switch
        {
            SuccessResult<RecipeDao> success => MapRecipe(
                success.Value,
                user.HasScope(Scopes.BooksWrite)
            ),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to create recipes in this book."
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected create recipe result."),
        };
    }

    /// <summary>
    /// Updates a recipe under its observed version, preserving omitted fields.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="version">the observed recipe version</param>
    /// <param name="name">the new recipe name</param>
    /// <param name="shortDescription">the new recipe short description</param>
    /// <param name="details">the new recipe details in markdown</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated recipe</returns>
    [McpServerTool(
        Name = ToolNames.UpdateRecipe,
        Title = "Update recipe",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description(
        "Update a recipe's name, short description, or details under its observed version, preserving omitted fields. Call get_recipe_authoring_guide before writing recipe details."
    )]
    public async Task<RecipeView> UpdateRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Observed recipe version.")] string version,
        [Description("New recipe name (1-128 characters).")] string? name = null,
        [Description("New recipe short description (0-256 characters).")]
            string? shortDescription = null,
        [Description(
            "New recipe details in markdown (0-1048576 characters), using Reciplex ingredient and tool syntax where appropriate; call get_recipe_authoring_guide for syntax and examples."
        )]
            string? details = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "recipeKey",
            "version",
            "name",
            "shortDescription",
            "details",
            "account"
        );
        // Optional strings bind to null both when omitted and when supplied as null;
        // inspect raw arguments to treat omission as "preserve" and explicit null as invalid.
        bool hasName = context.Params?.Arguments?.ContainsKey("name") == true;
        bool hasShortDescription =
            context.Params?.Arguments?.ContainsKey("shortDescription") == true;
        bool hasDetails = context.Params?.Arguments?.ContainsKey("details") == true;
        if (!hasName && !hasShortDescription && !hasDetails)
        {
            throw McpToolException.Validation(
                "At least one of name, shortDescription, or details is required."
            );
        }

        if (hasName && name is null)
        {
            throw McpToolException.Validation("Name must not be null.", "name");
        }

        if (hasShortDescription && shortDescription is null)
        {
            throw McpToolException.Validation(
                "Short description must not be null.",
                "shortDescription"
            );
        }

        if (hasDetails && details is null)
        {
            throw McpToolException.Validation("Details must not be null.", "details");
        }

        VersionValidator.ValidateOrThrow(version);
        long recipeId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            recipeKey,
            "recipeKey",
            "Recipe key",
            "Recipe was not found."
        );

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            await recipesService.GetRecipeAsync(
                recipeId,
                resolvedAccount.UserId,
                cancellationToken
            );
        RecipeDao current = currentResult.Result switch
        {
            SuccessResult<RecipeDao> success => success.Value,
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            _ => throw new InvalidOperationException("Unexpected get recipe result."),
        };

        // bail early if the recipe has been updated
        if (current.ConcurrencyTag != version)
        {
            throw await MapConflictAsync(
                recipeKey,
                recipeId,
                resolvedAccount.UserId,
                new ConflictResult(current.ConcurrencyTag),
                cancellationToken
            );
        }

        // Omitted fields preserve current values, while supplied fields replace them.
        // Unlike the REST full-replace update, callers may send only the fields to change;
        // the full merged recipe is still replaced in the domain update below.
        string updatedName = hasName && name is not null ? name : current.Name;
        string updatedShortDescription =
            hasShortDescription && shortDescription is not null
                ? shortDescription
                : current.ShortDescription;
        string updatedDetails = hasDetails && details is not null ? details : current.Details;
        UpdateRecipeArgs updateArgs = new()
        {
            Name = updatedName,
            ShortDescription = updatedShortDescription,
            Details = updatedDetails,
        };
        McpArgumentValidator.ThrowFirstErrorIfInvalid(
            await new UpdateRecipeArgsValidator().ValidateAsync(updateArgs, cancellationToken)
        );

        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > updateResult = await recipesService.UpdateRecipeAsync(
            recipeId,
            resolvedAccount.UserId,
            version,
            updateArgs,
            cancellationToken
        );

        return updateResult.Result switch
        {
            SuccessResult<RecipeDao> success => MapRecipe(
                success.Value,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to update this recipe."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await MapConflictAsync(
                recipeKey,
                recipeId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected update recipe result."),
        };
    }

    /// <summary>
    /// Deletes a recipe under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="version">the observed recipe version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.DeleteRecipe,
        Title = "Delete recipe",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description("Delete a recipe under its observed version.")]
    public async Task DeleteRecipeAsync(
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
        long recipeId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            recipeKey,
            "recipeKey",
            "Recipe key",
            "Recipe was not found."
        );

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
        > deleteResult = await recipesService.QueueRecipeDeleteAsync(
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
                    "You do not have permission to delete this recipe."
                );
            case ConflictResult conflict:
                throw await MapConflictAsync(
                    recipeKey,
                    recipeId,
                    resolvedAccount.UserId,
                    conflict,
                    cancellationToken
                );
            default:
                throw new InvalidOperationException("Unexpected delete recipe result.");
        }
    }

    /// <summary>
    /// Maps a stale recipe mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    private Task<McpToolException> MapConflictAsync(
        string recipeKey,
        long recipeId,
        long accountUserId,
        ConflictResult conflict,
        CancellationToken cancellationToken
    ) =>
        McpConflictMapper.MapAsync(
            "recipe",
            recipeKey,
            "Recipe was not found.",
            conflict,
            async ct =>
            {
                DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> current =
                    await recipesService.GetRecipeAsync(recipeId, accountUserId, ct);
                return current.Result switch
                {
                    SuccessResult<RecipeDao> success => success.Value.ConcurrencyTag,
                    NotFoundResult => null,
                    _ => throw new InvalidOperationException("Unexpected get recipe result."),
                };
            },
            cancellationToken
        );

    /// <summary>
    /// Maps a recipe for the resolved account.
    /// </summary>
    /// <param name="recipe">the recipe domain object</param>
    /// <param name="hasBooksWriteScope">whether the caller has the books write scope</param>
    /// <returns>the MCP recipe result</returns>
    private RecipeView MapRecipe(RecipeDao recipe, bool hasBooksWriteScope) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.BookId),
            Name = recipe.Name,
            ShortDescription = recipe.ShortDescription,
            Details = recipe.Details,
            MayEdit = recipe.MayEdit && hasBooksWriteScope,
            Version = recipe.ConcurrencyTag,
        };

    /// <summary>
    /// Maps a recipe list entry for the resolved account.
    /// </summary>
    /// <param name="recipe">the recipe list entry</param>
    /// <returns>the MCP recipe summary</returns>
    private RecipeSummary MapRecipeSummary(RecipeListEntryDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Id),
            Name = recipe.Name,
            ShortDescription = recipe.ShortDescription,
            BookKey = stringIdProvider.AsString(recipe.BookId),
            Version = recipe.ConcurrencyTag,
        };
}
