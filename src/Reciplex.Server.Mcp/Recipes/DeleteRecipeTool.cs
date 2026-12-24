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
/// Deletes a recipe accessible to the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps recipe ids to opaque recipe keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="conflictMapper">maps stale recipe mutations to tool errors</param>
[McpServerToolType]
public sealed class DeleteRecipeTool(
    IRecipesService recipesService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    RecipeConflictMapper conflictMapper
)
{
    /// <summary>
    /// The tool name for deleting a recipe.
    /// </summary>
    public const string ToolName = "delete_recipe";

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
        Name = ToolName,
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
                throw await conflictMapper.MapAsync(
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
}
