using Microsoft.AspNetCore.Http;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Builds public URLs returned by MCP tools from the current HTTP request.
/// </summary>
/// <param name="httpContextAccessor">provides the current HTTP request</param>
public sealed class McpPublicUrlBuilder(IHttpContextAccessor httpContextAccessor)
{
    /// <summary>
    /// Builds the invitation URL for a recipe book share key.
    /// </summary>
    /// <param name="bookKey">the book key</param>
    /// <param name="shareKey">the book share key</param>
    /// <returns>the public invitation URL</returns>
    public string BuildBookInvitationUrl(string bookKey, string shareKey)
    {
        HttpContext httpContext =
            httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("No active HTTP context.");
        HttpRequest request = httpContext.Request;
        return $"{request.Scheme}://{request.Host}/books/{Uri.EscapeDataString(bookKey)}/invitation/{Uri.EscapeDataString(shareKey)}";
    }
}
