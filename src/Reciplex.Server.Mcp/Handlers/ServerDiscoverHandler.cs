using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Handlers;

/// <summary>
/// Handles <c>server/discover</c> requests.
/// </summary>
public sealed class ServerDiscoverHandler : IMcpCommandHandler
{
    /// <inheritdoc />
    public string Method => McpMethods.ServerDiscover;

    /// <inheritdoc />
    public Task<JsonRpcResponse> HandleAsync(
        JsonRpcRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        DiscoverResult result = new(
            [McpProtocol.Version],
            new ServerCapabilities(new ToolsCapability(ListChanged: false))
        );

        return Task.FromResult<JsonRpcResponse>(new JsonRpcResultResponse(request.Id, result));
    }
}
