using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Discovery;

/// <summary>
/// A paginated search result.
/// </summary>
public sealed class SearchResultPage
{
    /// <summary>
    /// The page items in relevance order.
    /// </summary>
    [JsonPropertyName("items")]
    public required IReadOnlyList<SearchResultItem> Items { get; init; }

    /// <summary>
    /// The next search offset, omitted on the last page.
    /// </summary>
    [JsonPropertyName("nextOffset")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NextOffset { get; init; }
}
