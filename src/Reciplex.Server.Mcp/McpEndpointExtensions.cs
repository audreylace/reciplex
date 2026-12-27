using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Options;
using Reciplex.Server.Mcp.Authorization;

namespace Reciplex.Server.Mcp;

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
    /// The authentication scheme used to fail closed when bearer authentication is unavailable.
    /// </summary>
    internal const string UnavailableAuthenticationScheme = "ReciplexMcpUnavailable";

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

        string authenticationScheme = IsJwtBearerAuthenticationEnabled(app)
            ? JwtBearerDefaults.AuthenticationScheme
            : UnavailableAuthenticationScheme;

        return app.MapMcp(Path)
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(authenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new McpScopeRequirement(Scopes.Mcp));
            });
    }

    /// <summary>
    /// Determines whether JWT bearer authentication is enabled and registered by the host.
    /// </summary>
    /// <param name="app">the application to inspect</param>
    /// <returns><c>true</c> when bearer authentication is enabled and registered; otherwise <c>false</c></returns>
    private static bool IsJwtBearerAuthenticationEnabled(WebApplication app)
    {
        ReciplexJwtOptions jwtOptions = app.Services
            .GetRequiredService<IOptions<ReciplexJwtOptions>>()
            .Value;
        if (!jwtOptions.Enable)
        {
            return false;
        }

        AuthenticationScheme? jwtScheme = app
            .Services.GetRequiredService<IAuthenticationSchemeProvider>()
            .GetSchemeAsync(JwtBearerDefaults.AuthenticationScheme)
            .GetAwaiter()
            .GetResult();
        return jwtScheme is not null;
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
