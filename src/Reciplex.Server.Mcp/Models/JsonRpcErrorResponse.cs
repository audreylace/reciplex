using System.Text.Json;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// JSON-RPC 2.0 error response.
/// </summary>
/// <param name="id">the id of the request to echo back, if one could be determined</param>
/// <param name="code">the numeric JSON-RPC error code</param>
/// <param name="message">a short description of the error</param>
/// <param name="data">optional additional error data</param>
public sealed class JsonRpcErrorResponse(
    JsonElement? id,
    int code,
    string message,
    object? data = null
) : JsonRpcResponse(id)
{
    /// <summary>
    /// The error details.
    /// </summary>
    public JsonRpcErrorDetail Error { get; } = new(code, message, data);
}
