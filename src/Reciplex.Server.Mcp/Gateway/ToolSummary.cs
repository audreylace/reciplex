using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Compact workflow tool summary returned by <c>list_tools</c>.
/// </summary>
/// <param name="name">the tool name</param>
/// <param name="category">the catalog category</param>
/// <param name="summary">the one-line summary</param>
/// <param name="annotations">the SDK tool annotations</param>
public sealed record ToolSummary(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("annotations")] ToolAnnotations? Annotations
);
