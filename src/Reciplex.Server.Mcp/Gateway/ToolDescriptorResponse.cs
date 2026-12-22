using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Full workflow tool descriptor returned by <c>get_tool</c>.
/// </summary>
/// <param name="name">the tool name</param>
/// <param name="category">the catalog category</param>
/// <param name="title">the SDK tool title</param>
/// <param name="description">the SDK tool description</param>
/// <param name="inputSchema">the SDK input schema</param>
/// <param name="outputSchema">the SDK output schema</param>
/// <param name="annotations">the SDK tool annotations</param>
public sealed record ToolDescriptorResponse(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("inputSchema")] JsonElement InputSchema,
    [property: JsonPropertyName("outputSchema")] JsonElement? OutputSchema,
    [property: JsonPropertyName("annotations")] ToolAnnotations? Annotations
);
