using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Requires the HTTP request body to use the <c>application/json</c> content type
/// required for JSON-RPC messages.
/// </summary>
public sealed class McpJsonContentTypeFilter : IActionFilter
{
    /// <inheritdoc />
    public void OnActionExecuting(ActionExecutingContext context)
    {
        MediaTypeHeaderValue? contentType = context
            .HttpContext.Request.GetTypedHeaders()
            .ContentType;
        bool hasUtf8Charset =
            contentType?.Charset is not { } charset
            || string.IsNullOrEmpty(charset.Value)
            || string.Equals(charset.Value, "utf-8", StringComparison.OrdinalIgnoreCase);
        if (
            contentType is null
            || !string.Equals(
                contentType.MediaType.Value,
                "application/json",
                StringComparison.OrdinalIgnoreCase
            )
            || !hasUtf8Charset
        )
        {
            context.Result = new StatusCodeResult(StatusCodes.Status415UnsupportedMediaType);
        }
    }

    /// <inheritdoc />
    public void OnActionExecuted(ActionExecutedContext context) { }
}
