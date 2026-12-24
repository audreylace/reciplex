using System.ComponentModel;
using System.Security.Claims;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// Creates recipes in editable books for the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="recipeMapper">maps recipes to MCP result shapes</param>
[McpServerToolType]
public sealed class CreateRecipeTool(
    IRecipesService recipesService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpRecipeMapper recipeMapper
)
{
    /// <summary>
    /// The tool name for creating a recipe.
    /// </summary>
    public const string ToolName = "create_recipe";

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
        Name = ToolName,
        Title = "Create recipe",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [Description("Create a new recipe in a book the resolved account can edit.")]
    public async Task<RecipeView> CreateRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Recipe name (1-128 characters).")] string name,
        [Description("Recipe short description (0-256 characters).")] string shortDescription,
        [Description("Recipe details in markdown (0-1048576 characters).")] string details,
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
        McpArgumentValidator.ThrowIfInvalid(validationResult);
        if (stringIdProvider.AsLong(bookKey) is not long bookId || bookId < 0)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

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
            SuccessResult<RecipeDao> success => recipeMapper.Map(success.Value),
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
}
