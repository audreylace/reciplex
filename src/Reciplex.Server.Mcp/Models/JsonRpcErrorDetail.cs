using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Details of a JSON-RPC 2.0 error.
/// </summary>
/// <param name="Code">the numeric JSON-RPC error code</param>
/// <param name="Message">a short description of the error</param>
/// <param name="Data">optional additional error data</param>
public sealed record class JsonRpcErrorDetail(
    int Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data = null
);
