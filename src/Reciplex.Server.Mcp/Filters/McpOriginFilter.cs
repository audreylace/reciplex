using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Validates the optional HTTP <c>Origin</c> header as required by MCP Streamable HTTP
/// to prevent DNS rebinding attacks.
/// </summary>
public sealed class McpOriginFilter : IAuthorizationFilter
{
    /// <inheritdoc />
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        HttpRequest request = context.HttpContext.Request;
        if (
            !request.Headers.TryGetValue(HeaderNames.Origin, out StringValues origins)
            || origins.Count == 0
        )
        {
            return;
        }

        if (origins.Count == 1 && HasMatchingOrigin(request, origins[0]))
        {
            return;
        }

        context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }

    private static bool HasMatchingOrigin(HttpRequest request, string? origin)
    {
        if (
            string.IsNullOrWhiteSpace(origin)
            || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri)
        )
        {
            return false;
        }

        if (
            originUri.UserInfo.Length > 0
            || originUri.AbsolutePath != "/"
            || originUri.Query.Length > 0
            || originUri.Fragment.Length > 0
        )
        {
            return false;
        }

        int requestPort = request.Host.Port ?? (request.IsHttps ? 443 : 80);
        return string.Equals(originUri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(originUri.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
            && originUri.Port == requestPort;
    }
}
