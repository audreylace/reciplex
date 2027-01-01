using NodaTime;

namespace Reciplex.Server.Database.RecipesDomain;

/// <summary>
/// A trashed recipe with its book context
/// </summary>
public class TrashedRecipeDao
{
    /// <summary>
    /// Summary information about the recipe
    /// </summary>
    public required RecipeListEntryDao Recipe { get; init; }

    /// <summary>
    /// Name of the book holding the recipe
    /// </summary>
    public required string BookName { get; init; }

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
