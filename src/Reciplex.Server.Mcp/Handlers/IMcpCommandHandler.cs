using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Handlers;

/// <summary>
/// Handles one MCP JSON-RPC command.
/// </summary>
public interface IMcpCommandHandler
{
    /// <summary>
    /// The JSON-RPC method name handled by this command handler.
    /// </summary>
    string Method { get; }

    /// <summary>
    /// Handles a validated MCP JSON-RPC request.
    /// </summary>
    /// <param name="request">the validated request</param>
    /// <param name="httpContext">the HTTP context for the request</param>
    /// <param name="cancellationToken">token that cancels when the client closes the connection</param>
    /// <returns>the JSON-RPC response</returns>
    Task<JsonRpcResponse> HandleAsync(
        JsonRpcRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken
    );
}
