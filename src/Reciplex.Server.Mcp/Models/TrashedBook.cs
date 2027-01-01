namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A trashed recipe book owned by the resolved account.
/// </summary>
public sealed class TrashedBook
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The book name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The book short description.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// When the book was moved to trash, in ISO 8601 UTC format.
    /// </summary>
    public required string TrashedTime { get; init; }

    /// <summary>
    /// When the book may be permanently purged, in ISO 8601 UTC format.
    /// </summary>
    public required string PurgeAfter { get; init; }

    /// <summary>
    /// The number of recipes in the book.
    /// </summary>
    public required int RecipeCount { get; init; }

    /// <summary>
    /// The opaque book version used for later restore or purge mutations.
    /// </summary>
    public required string Version { get; init; }
}
