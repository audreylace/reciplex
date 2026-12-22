using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Handlers;

/// <summary>
/// Handles <c>tools/call</c> requests.
/// </summary>
public sealed class ToolsCallHandler : IMcpCommandHandler
{
    /// <inheritdoc />
    public string Method => McpMethods.ToolsCall;

    /// <inheritdoc />
    public Task<JsonRpcResponse> HandleAsync(
        JsonRpcRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        if (
            request.Params is not { ValueKind: JsonValueKind.Object } parameters
            || !parameters.TryGetProperty("name", out JsonElement nameElement)
            || nameElement.ValueKind != JsonValueKind.String
        )
        {
            return Task.FromResult<JsonRpcResponse>(
                new JsonRpcErrorResponse(request.Id, McpErrorCodes.InvalidParams, "Invalid params")
            );
        }

        string? name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult<JsonRpcResponse>(
                new JsonRpcErrorResponse(request.Id, McpErrorCodes.InvalidParams, "Invalid params")
            );
        }

        return Task.FromResult<JsonRpcResponse>(
            new JsonRpcErrorResponse(
                request.Id,
                McpErrorCodes.InvalidParams,
                "Unknown tool: " + name
            )
        );
    }
}
