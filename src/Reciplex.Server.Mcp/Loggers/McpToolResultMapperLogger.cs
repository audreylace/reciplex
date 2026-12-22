using Microsoft.Extensions.Logging;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Loggers;

static partial class McpToolResultMapperLogger
{
    [LoggerMessage(LogLevel.Error, "Unexpected error while executing MCP tool '{ToolName}'.")]
    public static partial void Error_ToolExecutionFailed(
        this ILogger<McpToolResultMapper> logger,
        string ToolName,
        Exception ex
    );
}
