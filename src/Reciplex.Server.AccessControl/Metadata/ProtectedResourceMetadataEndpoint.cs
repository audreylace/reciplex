using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Reciplex.Server.AccessControl.Options;

namespace Reciplex.Server.AccessControl.Metadata;

/// <summary>
/// Maps the OAuth 2.0 protected resource metadata endpoint.
/// </summary>
public static class ProtectedResourceMetadataEndpoint
{
    internal const string Path = "/.well-known/oauth-protected-resource";

    /// <summary>
    /// Builds the protected resource metadata URL for a configured domain.
    /// </summary>
    /// <param name="domain">the configured public domain</param>
    /// <returns>the absolute metadata URL or null if the domain is invalid</returns>
    internal static string? BuildMetadataUrl(string? domain)
    {
        if (
            string.IsNullOrWhiteSpace(domain)
            || !Uri.TryCreate(domain, UriKind.Absolute, out Uri? baseUri)
        )
        {
            return null;
        }

        UriBuilder builder = new(baseUri)
        {
            Path = Path,
            Query = "",
            Fragment = "",
        };
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>
    /// Maps the protected resource metadata endpoint.
    /// </summary>
    /// <param name="app">the application to map the endpoint on</param>
    /// <param name="resourcePaths">resource paths for path-scoped metadata endpoints</param>
    /// <returns><paramref name="app"/></returns>
    public static WebApplication MapProtectedResourceMetadata(
        this WebApplication app,
        params string[] resourcePaths
    )
    {
        app.MapGet(Path, GetMetadata);
        foreach (string resourcePath in resourcePaths)
        {
            app.MapGet($"{Path}{resourcePath}", GetMetadata);
        }

        return app;
    }

    /// <summary>
    /// Builds the protected resource metadata response.
    /// </summary>
    /// <param name="oidcOptions">the OpenID Connect options</param>
    /// <param name="jwtOptions">the JWT options</param>
    /// <returns>the metadata response, or 404 when JWT authentication is disabled</returns>
    private static IResult GetMetadata(
        IOptions<ReciplexOpenIdConnectOptions> oidcOptions,
        IOptions<ReciplexJwtOptions> jwtOptions
    )
    {
        if (!jwtOptions.Value.Enable)
        {
            return TypedResults.NotFound();
        }

        string resource = oidcOptions.Value.Audience;
        string[] authorizationServers =
            oidcOptions.Value.Enable && !string.IsNullOrWhiteSpace(oidcOptions.Value.Authority)
                ? [oidcOptions.Value.Authority]
                : [];

        return Results.Ok(
            new ProtectedResourceMetadataResponse
            {
                Resource = resource,
                AuthorizationServers =
                    authorizationServers.Length == 0 ? null : authorizationServers,
                BearerMethodsSupported = ["header"],
                ScopesSupported = [.. Scopes.Supported],
            }
        );
    }
}
