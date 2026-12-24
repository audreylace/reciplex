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
/// Gets a recipe accessible to the resolved account.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
/// <param name="stringIdProvider">maps recipe ids to opaque recipe keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="recipeMapper">maps recipes to MCP result shapes</param>
[McpServerToolType]
public sealed class GetRecipeTool(
    IRecipesService recipesService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpRecipeMapper recipeMapper
)
{
    /// <summary>
    /// The tool name for getting a recipe.
    /// </summary>
    public const string ToolName = "get_recipe";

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
        Name = ToolName,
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
        if (stringIdProvider.AsLong(recipeKey) is not long recipeId || recipeId < 0)
        {
            throw McpToolException.NotFound("Recipe was not found.");
        }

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
            SuccessResult<RecipeDao> success => recipeMapper.Map(success.Value),
            NotFoundResult => throw McpToolException.NotFound("Recipe was not found."),
            _ => throw new InvalidOperationException("Unexpected get recipe result."),
        };
    }
}
