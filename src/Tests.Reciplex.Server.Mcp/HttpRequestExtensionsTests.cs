using Microsoft.AspNetCore.Http;
using Reciplex.Server.Mcp;

namespace Tests.Reciplex.Server.Mcp;

public sealed class HttpRequestExtensionsTests
{
    private const string HeaderName = "X-Test";

    [Fact]
    public void TryGetSingleRequestHeader_SingleHeaderValue_ReturnsTrue()
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Headers[HeaderName] = "value";

        bool result = httpContext.Request.TryGetSingleRequestHeader(HeaderName, out string value);

        Assert.True(result);
        Assert.Equal("value", value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryGetSingleRequestHeader_SingleBlankHeaderValue_ReturnsFalse(string? input)
    {
        DefaultHttpContext httpContext = new();
        if (input is not null)
        {
            httpContext.Request.Headers[HeaderName] = input;
        }

        bool result = httpContext.Request.TryGetSingleRequestHeader(HeaderName, out string value);

        Assert.False(result);
        Assert.Equal("", value);
    }

    [Fact]
    public void TryGetSingleRequestHeader_MultipleHeaderValues_ReturnsFalse()
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Headers[HeaderName] = new(["one", "two"]);

        bool result = httpContext.Request.TryGetSingleRequestHeader(HeaderName, out string value);

        Assert.False(result);
        Assert.Equal("", value);
    }
}
