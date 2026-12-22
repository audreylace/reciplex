using System.Text.Json;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Filters;
using Reciplex.Server.Mcp.Models;

namespace Tests.Reciplex.Server.Mcp.Filters;

public sealed class McpExceptionFilterTests
{
    [Fact]
    public void OnException_ReturnsInternalErrorWithRequestIdAndLogs()
    {
        InvalidOperationException exception = new("boom");
        ILogger<McpExceptionFilter> logger = A.Fake<ILogger<McpExceptionFilter>>();
        A.CallTo(() => logger.IsEnabled(LogLevel.Error)).Returns(true);
        DefaultHttpContext httpContext = new();
        httpContext.Items[McpExceptionFilter.RequestIdItemKey] = JsonElement.Parse("1");
        ExceptionContext context = CreateContext(httpContext, exception);
        McpExceptionFilter filter = new(logger);

        filter.OnException(context);

        Assert.True(context.ExceptionHandled);
        JsonResult result = Assert.IsType<JsonResult>(context.Result);
        JsonRpcErrorResponse error = Assert.IsType<JsonRpcErrorResponse>(result.Value);
        Assert.Equal(1, error.Id!.Value.GetInt32());
        Assert.Equal(McpErrorCodes.InternalError, error.Error.Code);
        Assert.Equal("Internal error", error.Error.Message);
        A.CallTo(logger)
            .Where(call =>
                call.Method.Name == "Log"
                && call.GetArgument<LogLevel>(0) == LogLevel.Error
                && call.GetArgument<Exception>(3) == exception
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public void OnException_ClientCancellation_IsNotHandled()
    {
        using CancellationTokenSource cancellationTokenSource = new();
        cancellationTokenSource.Cancel();
        DefaultHttpContext httpContext = new() { RequestAborted = cancellationTokenSource.Token };
        ILogger<McpExceptionFilter> logger = A.Fake<ILogger<McpExceptionFilter>>();
        ExceptionContext context = CreateContext(
            httpContext,
            new OperationCanceledException(cancellationTokenSource.Token)
        );
        McpExceptionFilter filter = new(logger);

        filter.OnException(context);

        Assert.False(context.ExceptionHandled);
        Assert.Null(context.Result);
    }

    private static ExceptionContext CreateContext(HttpContext httpContext, Exception exception)
    {
        ActionContext actionContext = new(httpContext, new RouteData(), new ActionDescriptor());
        return new ExceptionContext(actionContext, []) { Exception = exception };
    }
}
