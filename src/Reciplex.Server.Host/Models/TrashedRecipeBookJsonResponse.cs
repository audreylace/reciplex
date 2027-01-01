namespace Reciplex.Server.Host.Models;

/// <summary>
/// Information about a trashed recipe book
/// </summary>
public class TrashedRecipeBookJsonResponse
{
    /// <summary>
    /// The unique key identifying this book
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The book's name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// A short plain text description of the book
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// When the book was moved to the trash
    /// </summary>
    public required NodaTime.Instant TrashedTime { get; init; }

    /// <summary>
    /// When the book may be permanently purged
    /// </summary>
    public required NodaTime.Instant PurgeAfter { get; init; }

    /// <summary>
    /// Number of recipes in the book
    /// </summary>
    public required int RecipeCount { get; init; }

    /// <summary>
    /// Tag for optimistic concurrency
    /// </summary>
    public required string ConcurrencyTag { get; init; }
}
