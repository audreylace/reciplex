namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A recipe list entry accessible to the resolved account.
/// </summary>
public sealed class RecipeSummary
{
    /// <summary>
    /// The opaque recipe key.
    /// </summary>
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The recipe name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The recipe short description.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The opaque key of the book containing the recipe.
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The opaque recipe version used for later mutations.
    /// </summary>
    public required string Version { get; init; }
}
