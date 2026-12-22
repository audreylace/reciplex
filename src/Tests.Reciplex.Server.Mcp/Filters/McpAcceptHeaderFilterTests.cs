using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Reciplex.Server.Mcp.Filters;

namespace Tests.Reciplex.Server.Mcp.Filters;

public sealed class McpAcceptHeaderFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("text/event-stream")]
    [InlineData("application/json;q=0")]
    [InlineData("*/*;q=0")]
    public void OnActionExecuting_UnsupportedAcceptHeader_ReturnsNotAcceptable(string? accept)
    {
        ActionExecutingContext context = CreateContext(accept);
        McpAcceptHeaderFilter filter = new();

        filter.OnActionExecuting(context);

        StatusCodeResult result = Assert.IsType<StatusCodeResult>(context.Result);
        Assert.Equal(StatusCodes.Status406NotAcceptable, result.StatusCode);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json, text/event-stream")]
    [InlineData("application/*")]
    [InlineData("*/*")]
    public void OnActionExecuting_AcceptableAcceptHeader_IsAllowed(string accept)
    {
        ActionExecutingContext context = CreateContext(accept);
        McpAcceptHeaderFilter filter = new();

        filter.OnActionExecuting(context);

        Assert.Null(context.Result);
    }

    private static ActionExecutingContext CreateContext(string? accept)
    {
        DefaultHttpContext httpContext = new();
        if (accept is not null)
        {
            httpContext.Request.Headers.Accept = accept;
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
