namespace Reciplex.Server.AccessControl.Authentication;

/// <summary>
/// Mutates outbound requests to OIDC server targeting a different server
/// </summary>
/// <param name="authority">the configured OIDC authority origin</param>
/// <param name="backChannelOverride">the internal backchannel override origin</param>
/// <param name="innerHandler">the inner http handler to wrap</param>
public class OidcOverrideBackChannelRoutingHandler(
    Uri authority,
    Uri backChannelOverride,
    HttpMessageHandler innerHandler
) : DelegatingHandler(innerHandler)
{
    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Uri? requestUri = request.RequestUri;
        if (
            requestUri is null
            || !requestUri.IsAbsoluteUri
            || !string.Equals(
                requestUri.Scheme,
                authority.Scheme,
                StringComparison.OrdinalIgnoreCase
            )
            || !string.Equals(
                requestUri.IdnHost,
                authority.IdnHost,
                StringComparison.OrdinalIgnoreCase
            )
            || requestUri.Port != authority.Port
        )
        {
            throw new InvalidOperationException(
                "Backchannel request origin does not match the configured OIDC authority."
            );
        }

        var builder = new UriBuilder(requestUri)
        {
            Scheme = backChannelOverride.Scheme,
            Host = backChannelOverride.Host,
            Port = backChannelOverride.Port,
        };
        request.RequestUri = builder.Uri;
        request.Headers.Host = authority.IsDefaultPort
            ? authority.Host
            : $"{authority.Host}:{authority.Port}";

        return base.SendAsync(request, cancellationToken);
    }
}
