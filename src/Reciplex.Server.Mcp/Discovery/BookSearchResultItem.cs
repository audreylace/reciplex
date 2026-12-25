using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Discovery;

/// <summary>
/// A book returned by library search.
/// </summary>
public sealed class BookSearchResultItem : SearchResultItem
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

    /// <summary>
    /// The book name.
    /// </summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    /// The book short description.
    /// </summary>
    [JsonPropertyName("shortDescription")]
    public required string ShortDescription { get; init; }
}
