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
    public required IReadOnlyList<T> Items { get; init; }

    /// <summary>
    /// the next page cursor, omitted on the last page
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NextCursor { get; init; }
}
