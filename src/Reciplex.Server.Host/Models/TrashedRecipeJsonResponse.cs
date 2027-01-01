namespace Reciplex.Server.Host.Models;

/// <summary>
/// Information about an individually trashed recipe in an active recipe book
/// </summary>
public class TrashedRecipeJsonResponse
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
    /// The name of the book that holds this recipe
    /// </summary>
    public required string BookName { get; init; }

    /// <summary>
    /// When the recipe was moved to the trash
    /// </summary>
    public required NodaTime.Instant TrashedTime { get; init; }

    /// <summary>
    /// When the recipe may be permanently purged
    /// </summary>
    public required NodaTime.Instant PurgeAfter { get; init; }

    /// <summary>
    /// Tag for optimistic concurrency
    /// </summary>
    public required string ConcurrencyTag { get; init; }
}
