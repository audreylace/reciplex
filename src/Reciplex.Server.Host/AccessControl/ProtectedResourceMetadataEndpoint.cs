using Microsoft.Extensions.Options;
using Reciplex.Server.Host.Models;
using Reciplex.Server.Host.Options;

namespace Reciplex.Server.Host.AccessControl;

/// <summary>
/// Maps the OAuth 2.0 protected resource metadata endpoint.
/// </summary>
internal static class ProtectedResourceMetadataEndpoint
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
    /// <returns><paramref name="app"/></returns>
    public static WebApplication MapProtectedResourceMetadata(this WebApplication app)
    {
        app.MapGet(
            Path,
            (
                IOptions<RoutingOptions> routingOptions,
                IOptions<ReciplexOpenIdConnectOptions> oidcOptions,
                IOptions<ReciplexJwtOptions> jwtOptions
            ) =>
            {
                if (!jwtOptions.Value.Enable)
                {
                    return TypedResults.NotFound();
                }

                string resource = BuildMetadataUrl(routingOptions.Value.Domain) is not null
                    ? new Uri(routingOptions.Value.Domain, UriKind.Absolute).GetLeftPart(
                        UriPartial.Authority
                    )
                    : routingOptions.Value.Domain;
                string[] authorizationServers =
                    oidcOptions.Value.Enable
                    && !string.IsNullOrWhiteSpace(oidcOptions.Value.Authority)
                        ? [oidcOptions.Value.Authority]
                        : [];

                return Results.Ok(
                    new ProtectedResourceMetadataResponse
                    {
                        Resource = resource,
                        AuthorizationServers =
                            authorizationServers.Length == 0 ? null : authorizationServers,
                        BearerMethodsSupported = ["header"],
                        ScopesSupported = [.. Scopes.BrowserSession],
                    }
                );
            }
        );

        return app;
    }
}
