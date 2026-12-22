using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Paginated list of workflow tool summaries.
/// </summary>
public sealed class ToolListPage
{
    /// <summary>
    /// the page items
    /// </summary>
    [JsonPropertyName("items")]
    public required IReadOnlyList<ToolSummary> Items { get; init; }

    /// <summary>
    /// the next page cursor, omitted on the last page
    /// </summary>
    [JsonPropertyName("nextCursor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NextCursor { get; init; }
}
