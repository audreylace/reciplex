using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Full workflow tool descriptor returned by <c>get_tool</c>.
/// </summary>
public sealed class ToolDescriptorResponse
{
    /// <summary>
    /// the tool name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// the catalog category
    /// </summary>
    public required string Category { get; init; }

    /// <summary>
    /// the SDK tool title
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    /// <summary>
    /// the SDK tool description
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    /// <summary>
    /// the SDK input schema
    /// </summary>
    public required JsonElement InputSchema { get; init; }

    /// <summary>
    /// the SDK output schema
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? OutputSchema { get; init; }

    /// <summary>
    /// the SDK tool annotations
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolAnnotations? Annotations { get; init; }
}
