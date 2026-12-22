using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Requires the HTTP <c>Accept</c> header to allow a JSON response. MCP Streamable HTTP
/// clients normally advertise both <c>application/json</c> and <c>text/event-stream</c>.
/// </summary>
public sealed class McpAcceptHeaderFilter : IActionFilter
{
    /// <inheritdoc />
    public void OnActionExecuting(ActionExecutingContext context)
    {
        IList<MediaTypeHeaderValue> accept = context.HttpContext.Request.GetTypedHeaders().Accept;
        bool acceptsJson = false;
        foreach (MediaTypeHeaderValue mediaType in accept)
        {
            if (mediaType.Quality is <= 0)
            {
                continue;
            }

            bool wildcardType = string.Equals(mediaType.Type.Value, "*", StringComparison.Ordinal);
            bool jsonType = string.Equals(
                mediaType.Type.Value,
                "application",
                StringComparison.OrdinalIgnoreCase
            );
            bool wildcardSubType = string.Equals(
                mediaType.SubType.Value,
                "*",
                StringComparison.Ordinal
            );
            bool jsonSubType = string.Equals(
                mediaType.SubType.Value,
                "json",
                StringComparison.OrdinalIgnoreCase
            );
            if ((wildcardType && wildcardSubType) || (jsonType && (wildcardSubType || jsonSubType)))
            {
                acceptsJson = true;
            }
        }

        if (!acceptsJson)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status406NotAcceptable);
        }
    }

    /// <inheritdoc />
    public void OnActionExecuted(ActionExecutedContext context) { }
}
