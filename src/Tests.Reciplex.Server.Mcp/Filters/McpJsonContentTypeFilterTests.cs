using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Reciplex.Server.Mcp.Filters;

namespace Tests.Reciplex.Server.Mcp.Filters;

public sealed class McpJsonContentTypeFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("application/json-patch+json")]
    [InlineData("application/json; charset=utf-16")]
    [InlineData("text/plain")]
    public void OnActionExecuting_UnsupportedContentType_ReturnsUnsupportedMediaType(
        string? contentType
    )
    {
        ActionExecutingContext context = CreateContext(contentType);
        McpJsonContentTypeFilter filter = new();

        filter.OnActionExecuting(context);

        StatusCodeResult result = Assert.IsType<StatusCodeResult>(context.Result);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, result.StatusCode);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("APPLICATION/JSON")]
    public void OnActionExecuting_JsonContentType_IsAllowed(string contentType)
    {
        ActionExecutingContext context = CreateContext(contentType);
        McpJsonContentTypeFilter filter = new();

        filter.OnActionExecuting(context);

        Assert.Null(context.Result);
    }

    private static ActionExecutingContext CreateContext(string? contentType)
    {
        DefaultHttpContext httpContext = new();
        if (contentType is not null)
        {
            httpContext.Request.ContentType = contentType;
        }

        ActionContext actionContext = new(httpContext, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(
            actionContext,
            [],
            new Dictionary<string, object?>(),
            controller: new object()
        );
    }
}
