using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Reciplex.Server.Mcp.Controllers;

/// <summary>
/// Accepts stateless JSON-RPC requests for the 2026 revision of MCP.
/// </summary>
[ApiController]
[Route("mcp")]
[Authorize]
public class McpController : ControllerBase
{
    /// <summary>
    /// Handles a raw JSON-RPC request sent over the Streamable HTTP transport.
    /// </summary>
    /// <param name="cancellationToken">token that cancels when the client closes the connection</param>
    /// <returns>the JSON-RPC response</returns>
    [HttpPost]
    public async Task<IActionResult> Post(CancellationToken cancellationToken)
    {
        JsonDocument requestDocument;
        try
        {
            requestDocument = await JsonDocument.ParseAsync(
                Request.Body,
                cancellationToken: cancellationToken
            );
        }
        catch (JsonException)
        {
            return JsonRpcError(null, -32700, "Parse error");
        }

        using (requestDocument)
        {
            JsonElement root = requestDocument.RootElement;
            if (
                root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("jsonrpc", out JsonElement jsonRpcVersion)
                || jsonRpcVersion.ValueKind != JsonValueKind.String
                || jsonRpcVersion.GetString() != "2.0"
                || !root.TryGetProperty("method", out JsonElement method)
                || method.ValueKind != JsonValueKind.String
            )
            {
                return JsonRpcError(GetId(root), -32600, "Invalid Request");
            }

            bool hasId = root.TryGetProperty("id", out JsonElement id);
            if (
                hasId
                && id.ValueKind != JsonValueKind.String
                && id.ValueKind != JsonValueKind.Number
            )
            {
                return JsonRpcError(null, -32600, "Invalid Request");
            }

            if (!hasId)
            {
                return Accepted();
            }

            return JsonRpcError(id, -32601, "Method not found");
        }
    }

    private static JsonElement? GetId(JsonElement root)
    {
        if (
            root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("id", out JsonElement id)
            && (id.ValueKind == JsonValueKind.String || id.ValueKind == JsonValueKind.Number)
        )
        {
            return id;
        }

        return null;
    }

    private static JsonResult JsonRpcError(JsonElement? id, int code, string message)
    {
        object? idValue = id is { } idElement ? idElement.Clone() : null;
        return new JsonResult(
            new
            {
                jsonrpc = "2.0",
                id = idValue,
                error = new { code, message },
            }
        );
    }
}
