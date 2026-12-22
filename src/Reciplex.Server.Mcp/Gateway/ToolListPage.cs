using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Paginated list of workflow tool summaries.
/// </summary>
/// <param name="items">the page items</param>
/// <param name="nextCursor">the next page cursor, omitted on the last page</param>
public sealed record ToolListPage(
    [property: JsonPropertyName("items")] IReadOnlyList<ToolSummary> Items,
    [property: JsonPropertyName("nextCursor")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? NextCursor
);
