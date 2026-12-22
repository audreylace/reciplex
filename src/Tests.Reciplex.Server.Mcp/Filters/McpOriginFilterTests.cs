using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Reciplex.Server.Mcp.Filters;

namespace Tests.Reciplex.Server.Mcp.Filters;

public sealed class McpOriginFilterTests
{
    private const string OriginHeader = "Origin";

    [Fact]
    public void OnAuthorization_NoOriginHeader_IsAllowed()
    {
        AuthorizationFilterContext context = CreateContext();
        McpOriginFilter filter = new();

        filter.OnAuthorization(context);

        Assert.Null(context.Result);
    }

    [Theory]
    [InlineData("https://reciplex.test")]
    [InlineData("https://reciplex.test:443")]
    [InlineData("HTTPS://RECIPLEX.TEST")]
    public void OnAuthorization_MatchingOriginHeader_IsAllowed(string origin)
    {
        AuthorizationFilterContext context = CreateContext(origin);
        McpOriginFilter filter = new();

        filter.OnAuthorization(context);

        Assert.Null(context.Result);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://reciplex.test")]
    [InlineData("https://reciplex.test:8443")]
    [InlineData("https://reciplex.test/path")]
    [InlineData("https://reciplex.test?query")]
    [InlineData("not-a-uri")]
    [InlineData("null")]
    public void OnAuthorization_InvalidOriginHeader_ReturnsForbidden(string origin)
    {
        AuthorizationFilterContext context = CreateContext(origin);
        McpOriginFilter filter = new();

        filter.OnAuthorization(context);

        StatusCodeResult result = Assert.IsType<StatusCodeResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
    }

    [Fact]
    public void OnAuthorization_EmptyOriginHeader_ReturnsForbidden()
    {
        AuthorizationFilterContext context = CreateContext("");
        McpOriginFilter filter = new();

        filter.OnAuthorization(context);

        AssertForbidden(context);
    }

    [Fact]
    public void OnAuthorization_MultipleOriginHeaders_ReturnsForbidden()
    {
        AuthorizationFilterContext context = CreateContext(
            new StringValues(["https://reciplex.test", "https://evil.example"])
        );
        McpOriginFilter filter = new();

        filter.OnAuthorization(context);

        AssertForbidden(context);
    }

    private static void AssertForbidden(AuthorizationFilterContext context)
    {
        StatusCodeResult result = Assert.IsType<StatusCodeResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
    }

    private static AuthorizationFilterContext CreateContext(StringValues? origin = null)
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("reciplex.test");
        if (origin is not null)
        {
            httpContext.Request.Headers[OriginHeader] = origin.Value;
        }

        ActionContext actionContext = new(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, []);
    }
}
