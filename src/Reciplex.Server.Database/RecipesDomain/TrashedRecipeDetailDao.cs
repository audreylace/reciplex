using NodaTime;

namespace Reciplex.Server.Database.RecipesDomain;

/// <summary>
/// Full details for a trashed recipe, whether individually trashed or inside a trashed book
/// </summary>
public class TrashedRecipeDetailDao
{
    /// <summary>
    /// Information about the recipe
    /// </summary>
    public required RecipeDao Recipe { get; init; }

    /// <summary>
    /// Name of the book holding the recipe
    /// </summary>
    public required string BookName { get; init; }

    /// <summary>
    /// True when the recipe's book is also trashed
    /// </summary>
    public required bool BookTrashed { get; init; }

    /// <summary>
    /// True when the recipe was individually trashed
    /// </summary>
    public required bool IndividuallyTrashed { get; init; }

    /// <summary>
    /// When the recipe entered the trash. Uses the recipe's own trash time when set,
    /// otherwise the book's trash time.
    /// </summary>
    public required Instant TrashedTime { get; init; }

    /// <summary>
    /// When the recipe may be permanently purged. Uses the recipe's own deadline when set,
    /// otherwise the book's deadline.
    /// </summary>
    public required Instant PurgeAfter { get; init; }
}
