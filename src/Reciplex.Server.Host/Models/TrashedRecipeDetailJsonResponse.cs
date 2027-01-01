namespace Reciplex.Server.Host.Models;

/// <summary>
/// Full details of a trashed recipe
/// </summary>
public class TrashedRecipeDetailJsonResponse
{
    /// <summary>
    /// The unique key identifying this recipe
    /// </summary>
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The unique key of the book that holds this recipe
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The name of the book that holds this recipe
    /// </summary>
    public required string BookName { get; init; }

    /// <summary>
    /// The recipe's name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// A short plain text description of the recipe
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The recipe's details stored as a markdown document
    /// </summary>
    public required string Details { get; init; }

    /// <summary>
    /// True when the recipe's book is also trashed
    /// </summary>
    public required bool BookTrashed { get; init; }

    /// <summary>
    /// True when the recipe was individually moved to the trash
    /// </summary>
    public required bool IndividuallyTrashed { get; init; }

    /// <summary>
    /// When the recipe was created
    /// </summary>
    public required NodaTime.Instant Created { get; init; }

    /// <summary>
    /// When the recipe was last modified
    /// </summary>
    public required NodaTime.Instant LastModified { get; init; }

    /// <summary>
    /// When the recipe entered the trash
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
