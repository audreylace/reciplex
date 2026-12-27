using Microsoft.Extensions.Logging;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Loggers;

/// <summary>
/// Source-generated log messages for <see cref="McpToolResultMapper" />.
/// </summary>
static partial class McpToolResultMapperLogger
{
    /// <summary>
    /// Logs an unexpected error while executing an MCP tool.
    /// </summary>
    /// <param name="logger">the logger to write to</param>
    /// <param name="ToolName">the name of the tool that failed</param>
    /// <param name="ex">the unexpected exception</param>
    [LoggerMessage(LogLevel.Error, "Unexpected error while executing MCP tool '{ToolName}'.")]
    public static partial void Error_ToolExecutionFailed(
        this ILogger<McpToolResultMapper> logger,
        string ToolName,
        Exception ex
    );
}
