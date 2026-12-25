using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A paginated list result.
/// </summary>
/// <typeparam name="T">the item type</typeparam>
public sealed class Page<T>
{
    /// <summary>
    /// the page items
    /// </summary>
    [JsonPropertyName("items")]
    public required IReadOnlyList<T> Items { get; init; }

    /// <summary>
    /// the next page cursor, omitted on the last page
    /// </summary>
    [JsonPropertyName("nextCursor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NextCursor { get; init; }
}
