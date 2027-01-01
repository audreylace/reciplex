namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Full details of a trashed recipe.
/// </summary>
public sealed class TrashedRecipeDetail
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
    /// The recipe details in markdown.
    /// </summary>
    public required string Details { get; init; }

    /// <summary>
    /// Whether the recipe's book is also trashed.
    /// </summary>
    public required bool BookTrashed { get; init; }

    /// <summary>
    /// Whether the recipe was individually moved to trash.
    /// </summary>
    public required bool IndividuallyTrashed { get; init; }

    /// <summary>
    /// When the recipe was created, in ISO 8601 UTC format.
    /// </summary>
    public required string Created { get; init; }

    /// <summary>
    /// When the recipe was last modified, in ISO 8601 UTC format.
    /// </summary>
    public required string LastModified { get; init; }

    /// <summary>
    /// When the recipe entered the trash, in ISO 8601 UTC format.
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
