namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A recipe returned by library search.
/// </summary>
public sealed class RecipeSearchResultItem : SearchResultItem
{
    /// <summary>
    /// The opaque recipe key.
    /// </summary>
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The opaque key of the book containing the recipe.
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The recipe name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The recipe short description.
    /// </summary>
    public required string ShortDescription { get; init; }
}
