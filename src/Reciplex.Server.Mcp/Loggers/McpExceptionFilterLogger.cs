using Microsoft.Extensions.Logging;
using Reciplex.Server.Mcp.Filters;

namespace Reciplex.Server.Mcp.Loggers;

static partial class McpExceptionFilterLogger
{
    [LoggerMessage(LogLevel.Error, "Unhandled exception while processing an MCP request.")]
    public static partial void Error_UnhandledMcpException(
        this ILogger<McpExceptionFilter> logger,
        Exception exception
    );
}
