using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The raw JSON-RPC envelope received from a client.
/// </summary>
/// <param name="JsonRpc">the JSON-RPC protocol version</param>
/// <param name="Method">the JSON-RPC method name</param>
/// <param name="Id">the JSON-RPC request id, or undefined when omitted</param>
/// <param name="Params">the JSON-RPC request parameters, or undefined when omitted</param>
public sealed record class JsonRpcEnvelope(
    [property: JsonPropertyName("jsonrpc")] string? JsonRpc,
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("id")] JsonElement Id,
    [property: JsonPropertyName("params")] JsonElement Params
);
