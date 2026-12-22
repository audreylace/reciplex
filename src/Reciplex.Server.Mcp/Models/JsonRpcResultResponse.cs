using System.Text.Json;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// JSON-RPC 2.0 successful response.
/// </summary>
/// <param name="id">the id of the request this response corresponds to</param>
/// <param name="result">the result payload</param>
public sealed class JsonRpcResultResponse(JsonElement id, object? result) : JsonRpcResponse(id)
{
    /// <summary>
    /// The result payload.
    /// </summary>
    public object? Result { get; } = result;
}
