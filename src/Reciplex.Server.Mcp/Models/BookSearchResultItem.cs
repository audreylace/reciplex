namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A book returned by library search.
/// </summary>
public sealed class BookSearchResultItem : SearchResultItem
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
}
