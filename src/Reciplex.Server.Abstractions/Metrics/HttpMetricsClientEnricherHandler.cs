using System.Net.Http.Metrics;

namespace Reciplex.Server.Abstractions.Metrics;

/// <summary>
/// Labels http client with `reciplex_http.client_name` set to <paramref name="clientName"/>
/// </summary>
/// <param name="clientName">the http client name</param>
/// <param name="tagProvider">optional provider for additional low cardinality tags</param>
public class HttpMetricsClientEnricherHandler(
    string clientName,
    Func<HttpRequestMessage, IEnumerable<KeyValuePair<string, string>>>? tagProvider = null
) : DelegatingHandler
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        HttpMetricsEnrichmentContext.AddCallback(
            request,
            context =>
            {
                context.AddCustomTag("reciplex_http.client_name", clientName);

                if (tagProvider is not null)
                {
                    foreach (KeyValuePair<string, string> tag in tagProvider(request))
                    {
                        context.AddCustomTag(tag.Key, tag.Value);
                    }
                }
            }
        );

        return await base.SendAsync(request, cancellationToken);
    }
}
