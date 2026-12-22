using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Extensions for working with <see cref="HttpRequest"/>.
/// </summary>
public static class HttpRequestExtensions
{
    /// <summary>
    /// Reads a request header that must contain exactly one non-empty value.
    /// </summary>
    /// <param name="request">the HTTP request</param>
    /// <param name="headerName">the HTTP header name</param>
    /// <param name="value">the header value when valid, or an empty string otherwise</param>
    /// <returns><c>true</c> when the header has exactly one non-empty value; otherwise <c>false</c></returns>
    public static bool TryGetSingleRequestHeader(
        this HttpRequest request,
        string headerName,
        out string value
    )
    {
        value = "";
        return request.Headers.TryGetValue(headerName, out StringValues headerValues)
            && headerValues.TryGetSingleHeaderValue(out value);
    }
}
