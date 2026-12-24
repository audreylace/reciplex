using System.ComponentModel;
using System.Security.Claims;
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
/// Updates a recipe accessible to the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps recipe ids to opaque recipe keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="recipeMapper">maps recipes to MCP result shapes</param>
/// <param name="conflictMapper">maps stale recipe mutations to tool errors</param>
[McpServerToolType]
public sealed class UpdateRecipeTool(
    IRecipesService recipesService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpRecipeMapper recipeMapper,
    RecipeConflictMapper conflictMapper
)
{
    /// <summary>
    /// The tool name for updating a recipe.
    /// </summary>
    public const string ToolName = "update_recipe";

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
        Name = ToolName,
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
        "Update a recipe's name, short description, or details under its observed version, preserving omitted fields."
    )]
    public async Task<RecipeView> UpdateRecipeAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque recipe key.")] string recipeKey,
        [Description("Observed recipe version.")] string version,
        [Description("New recipe name (1-128 characters).")] string? name = null,
        [Description("New recipe short description (0-256 characters).")]
            string? shortDescription = null,
        [Description("New recipe details in markdown (0-1048576 characters).")]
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

        McpArgumentValidator.ThrowIfInvalid(
            await new VersionValidator().ValidateAsync(version, cancellationToken)
        );
        if (stringIdProvider.AsLong(recipeKey) is not long recipeId || recipeId < 0)
        {
            throw McpToolException.NotFound("Recipe was not found.");
        }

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
        McpArgumentValidator.ThrowIfInvalid(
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
            SuccessResult<RecipeDao> success => recipeMapper.Map(success.Value),
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to update this recipe."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await conflictMapper.MapAsync(
                recipeKey,
                recipeId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected update recipe result."),
        };
    }
}
