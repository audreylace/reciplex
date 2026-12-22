using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Handlers;

/// <summary>
/// Handles <c>tools/list</c> requests.
/// </summary>
public sealed class ToolsListHandler : IMcpCommandHandler
{
    /// <inheritdoc />
    public string Method => McpMethods.ToolsList;

    /// <inheritdoc />
    public Task<JsonRpcResponse> HandleAsync(
        JsonRpcRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult<JsonRpcResponse>(
            new JsonRpcResultResponse(request.Id, new ListToolsResult())
        );
    }
}
