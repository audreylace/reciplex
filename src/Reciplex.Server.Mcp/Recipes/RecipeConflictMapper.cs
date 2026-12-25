using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// Maps stale recipe mutations to version-conflict tool errors.
/// </summary>
/// <param name="recipesService">the recipes domain service</param>
public sealed class RecipeConflictMapper(IRecipesService recipesService)
{
    /// <summary>
    /// Maps a stale recipe mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="recipeKey">the opaque recipe key</param>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    public Task<McpToolException> MapAsync(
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
}
