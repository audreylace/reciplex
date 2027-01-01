using NodaTime;

namespace Reciplex.Server.Database.RecipeBooksDomain;

/// <summary>
/// A trashed recipe book
/// </summary>
public class TrashedRecipeBookDao
{
    /// <summary>
    /// Concise information about the book
    /// </summary>
    public required RecipeBookConciseDao Book { get; init; }

    /// <summary>
    /// When the book was trashed
    /// </summary>
    public required Instant TrashedTime { get; init; }

    /// <summary>
    /// When the book may be permanently purged
    /// </summary>
    public required Instant PurgeAfter { get; init; }

    /// <summary>
    /// Number of recipes in the book
    /// </summary>
    public required int RecipeCount { get; init; }

    /// <summary>
    /// The concurrency tag of the book
    /// </summary>
    public required string ConcurrencyTag { get; init; }
}
