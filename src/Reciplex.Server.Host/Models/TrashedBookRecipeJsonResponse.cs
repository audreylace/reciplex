namespace Reciplex.Server.Host.Models;

/// <summary>
/// Information about a recipe inside a trashed recipe book
/// </summary>
public class TrashedBookRecipeJsonResponse
{
    /// <summary>
    /// The unique key identifying this recipe
    /// </summary>
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The recipe's name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// A short plain text description of the recipe
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The unique key of the book that holds this recipe
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// True when the recipe was also individually moved to the trash
    /// </summary>
    public required bool IndividuallyTrashed { get; init; }

    /// <summary>
    /// When the recipe may be permanently purged
    /// </summary>
    public required NodaTime.Instant PurgeAfter { get; init; }

    /// <summary>
    /// Tag for optimistic concurrency
    /// </summary>
    public required string ConcurrencyTag { get; init; }
}
