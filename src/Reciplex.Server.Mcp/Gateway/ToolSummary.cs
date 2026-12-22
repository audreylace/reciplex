using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Compact workflow tool summary returned by <c>list_tools</c>.
/// </summary>
public sealed class ToolSummary
{
    /// <summary>
    /// the tool name
    /// </summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    /// the catalog category
    /// </summary>
    [JsonPropertyName("category")]
    public required string Category { get; init; }

    /// <summary>
    /// the SDK tool description
    /// </summary>
    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    /// <summary>
    /// the SDK tool annotations
    /// </summary>
    [JsonPropertyName("annotations")]
    public ToolAnnotations? Annotations { get; init; }
}
