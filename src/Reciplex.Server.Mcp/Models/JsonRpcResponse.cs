using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Base type for JSON-RPC 2.0 responses.
/// </summary>
/// <param name="id">the id of the request to echo back, if one could be determined</param>
public abstract class JsonRpcResponse(JsonElement? id)
{
    /// <summary>
    /// The JSON-RPC protocol version.
    /// </summary>
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; } = "2.0";

    /// <summary>
    /// The id of the request this response corresponds to, or null when the request id could not be determined.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Id { get; } = id is { } idElement ? idElement.Clone() : null;
}
