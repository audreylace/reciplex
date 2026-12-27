using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpPublicUrlBuilderTests
{
    [Fact]
    public void BuildBookInvitationUrl_WithRequest_EscapesBookAndShareKeys()
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("recipes.example");
        McpPublicUrlBuilder builder = new(new HttpContextAccessor { HttpContext = httpContext });

        string url = builder.BuildBookInvitationUrl("key/1", "share ?=key");

        Assert.Equal("https://recipes.example/books/key%2F1/invitation/share%20%3F%3Dkey", url);
    }

    [Fact]
    public void BuildBookInvitationUrl_WithoutHttpContext_ThrowsInvalidOperationException()
    {
        McpPublicUrlBuilder builder = new(new HttpContextAccessor { HttpContext = null });

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            builder.BuildBookInvitationUrl("key-10", "share-key")
        );

        Assert.Equal("No active HTTP context.", exception.Message);
    }
}
