namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// An individually trashed recipe in an active book.
/// </summary>
public sealed class TrashedRecipe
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
    /// The name of the book containing the recipe.
    /// </summary>
    public required string BookName { get; init; }

    /// <summary>
    /// The recipe name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The recipe short description.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// When the recipe was moved to trash, in ISO 8601 UTC format.
    /// </summary>
    public required string TrashedTime { get; init; }

    /// <summary>
    /// When the recipe may be permanently purged, in ISO 8601 UTC format.
    /// </summary>
    public required string PurgeAfter { get; init; }

    /// <summary>
    /// The opaque recipe version used for later restore or purge mutations.
    /// </summary>
    public required string Version { get; init; }
}
