using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Maps the Reciplex MCP endpoint and applies endpoint-level HTTP policy.
/// </summary>
/// <summary>
/// Extensions for mapping the Reciplex MCP endpoint and its HTTP policy.
/// </summary>
public static class McpEndpointExtensions
{
    /// <summary>
    /// The canonical MCP endpoint path.
    /// </summary>
    public const string Path = "/api/v1/mcp";

    /// <summary>
    /// Maps the JWT-authenticated stateless MCP endpoint with same-origin validation.
    /// </summary>
    /// <param name="app">the application to map the endpoint on</param>
    /// <returns>the endpoint convention builder</returns>
    public static IEndpointConventionBuilder MapReciplexMcp(this WebApplication app)
    {
        app.UseWhen(
            context => context.Request.Path.StartsWithSegments(Path),
            branch =>
                branch.Use(
                    async (context, next) =>
                    {
                        if (!HasAllowedOrigin(context.Request))
                        {
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            return;
                        }

                        await next(context);
                    }
                )
        );

        return app.MapMcp(Path)
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new McpScopeRequirement(Scopes.Mcp));
            });
    }

    /// <summary>
    /// Determines whether the request has no origin or a same-origin origin header.
    /// </summary>
    /// <param name="request">the incoming HTTP request</param>
    /// <returns><c>true</c> when the request origin is allowed; otherwise <c>false</c></returns>
    private static bool HasAllowedOrigin(HttpRequest request)
    {
        if (
            !request.Headers.TryGetValue(HeaderNames.Origin, out StringValues origins)
            || origins.Count == 0
        )
        {
            return true;
        }

        return origins.Count == 1 && HasMatchingOrigin(request, origins[0]);
    }

    /// <summary>
    /// Determines whether an origin header value matches the request host and scheme.
    /// </summary>
    /// <param name="request">the incoming HTTP request</param>
    /// <param name="origin">the origin header value</param>
    /// <returns><c>true</c> when the origin matches; otherwise <c>false</c></returns>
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
