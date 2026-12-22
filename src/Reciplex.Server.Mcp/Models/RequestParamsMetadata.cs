using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The metadata carried in MCP request parameters.
/// </summary>
/// <param name="Meta">the MCP request metadata</param>
public sealed record class RequestParamsMetadata(
    [property: JsonPropertyName("_meta")] RequestMetadata? Meta
);
