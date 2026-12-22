using System.Text.Json;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A validated MCP JSON-RPC request.
/// </summary>
/// <param name="id">the JSON-RPC request id</param>
/// <param name="method">the JSON-RPC method name</param>
/// <param name="parameters">the request parameters, if present</param>
/// <param name="protocolVersion">the MCP protocol version supplied in request metadata</param>
/// <param name="clientCapabilities">the client capabilities supplied in request metadata</param>
public sealed class JsonRpcRequest(
    JsonElement id,
    string method,
    JsonElement? parameters,
    string protocolVersion,
    JsonElement clientCapabilities
)
{
    /// <summary>
    /// The JSON-RPC request id.
    /// </summary>
    public JsonElement Id { get; } = id.Clone();

    /// <summary>
    /// The JSON-RPC method name.
    /// </summary>
    public string Method { get; } = method;

    /// <summary>
    /// The request parameters, if present.
    /// </summary>
    public JsonElement? Params { get; } = parameters?.Clone();

    /// <summary>
    /// The MCP protocol version supplied in the request metadata.
    /// </summary>
    public string ProtocolVersion { get; } = protocolVersion;

    /// <summary>
    /// The client capabilities supplied in the request metadata.
    /// </summary>
    public JsonElement ClientCapabilities { get; } = clientCapabilities.Clone();
}
