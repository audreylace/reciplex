using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Mcp.Loggers;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Converts unhandled controller exceptions into JSON-RPC internal error responses.
/// </summary>
/// <param name="logger">application logger</param>
public sealed class McpExceptionFilter(ILogger<McpExceptionFilter> logger) : IExceptionFilter
{
    /// <summary>
    /// The <see cref="HttpContext.Items"/> key containing the current JSON-RPC request id.
    /// </summary>
    public const string RequestIdItemKey = "Reciplex.Mcp.RequestId";

    /// <inheritdoc />
    public void OnException(ExceptionContext context)
    {
        Exception exception = context.Exception;
        if (
            exception is OperationCanceledException operationCanceledException
            && (
                context.HttpContext.RequestAborted.IsCancellationRequested
                || operationCanceledException.CancellationToken.IsCancellationRequested
            )
        )
        {
            return;
        }

        logger.Error_UnhandledMcpException(exception);

        JsonElement? requestId =
            context.HttpContext.Items.TryGetValue(RequestIdItemKey, out object? value)
            && value is JsonElement id
                ? id
                : null;
        context.Result = new JsonResult(
            new JsonRpcErrorResponse(requestId, McpErrorCodes.InternalError, "Internal error")
        );
        context.ExceptionHandled = true;
    }
}
