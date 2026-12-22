using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The MCP metadata supplied with a request.
/// </summary>
/// <param name="ProtocolVersion">the requested MCP protocol version</param>
/// <param name="ClientCapabilities">the client capabilities</param>
public sealed record class RequestMetadata(
    [property: JsonPropertyName("io.modelcontextprotocol/protocolVersion")] string? ProtocolVersion,
    [property: JsonPropertyName("io.modelcontextprotocol/clientCapabilities")]
        JsonElement ClientCapabilities
);
