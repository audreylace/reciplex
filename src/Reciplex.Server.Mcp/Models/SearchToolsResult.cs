using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Result of searching workflow tools, either as a category overview or as matches.
/// </summary>
public sealed class SearchToolsResult
{
    /// <summary>
    /// The result mode: <c>overview</c> or <c>matches</c>.
    /// </summary>
    [JsonPropertyName("mode")]
    public required string Mode { get; init; }

    /// <summary>
    /// Categories with at least one permitted tool; present only in overview mode.
    /// </summary>
    [JsonPropertyName("categories")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ToolCategoryOverview>? Categories { get; init; }

    /// <summary>
    /// Compact matching tool summaries; present only in matches mode.
    /// </summary>
    [JsonPropertyName("matches")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ToolSummary>? Matches { get; init; }

    /// <summary>
    /// Whether more matches exist beyond the returned page; present only in matches mode.
    /// </summary>
    [JsonPropertyName("hasMore")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HasMore { get; init; }
}
