using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Reciplex.Server.Mcp.Loggers;

namespace Reciplex.Server.Mcp.Errors;

/// <summary>
/// Maps tool failures to SDK tool results.
/// </summary>
/// <param name="logger">the logger used for unexpected failures</param>
public sealed class McpToolResultMapper(ILogger<McpToolResultMapper> logger)
{
    /// <summary>
    /// Executes a tool operation and maps failures to stable tool error results.
    /// </summary>
    /// <param name="action">the operation</param>
    /// <param name="toolName">the tool name for logging</param>
    /// <param name="cancellationToken">the request cancellation token</param>
    /// <returns>the tool result</returns>
    public async ValueTask<CallToolResult> ExecuteAsync(
        Func<ValueTask<CallToolResult>> action,
        string toolName,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await action();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (McpProtocolException)
        {
            throw;
        }
        catch (InputRequiredException)
        {
            throw;
        }
        catch (McpToolException exception)
        {
            return ErrorResult(exception);
        }
        catch (JsonException)
        {
            return ErrorResult(McpToolException.Validation("Invalid arguments.", "arguments"));
        }
        catch (ArgumentException exception) when (IsBindingFailure(exception))
        {
            return ErrorResult(McpToolException.Validation("Invalid arguments.", "arguments"));
        }
        catch (Exception exception)
        {
            logger.Error_ToolExecutionFailed(toolName, exception);
            return ErrorResult(McpToolException.Internal());
        }
    }

    /// <summary>
    /// Builds an error tool result from a tool exception.
    /// </summary>
    /// <param name="exception">the tool exception to map</param>
    /// <returns>the error tool result</returns>
    private static CallToolResult ErrorResult(McpToolException exception)
    {
        JsonObject error = new() { ["code"] = exception.Code, ["message"] = exception.Message };
        if (exception.Details is not null)
        {
            error["details"] = exception.Details.DeepClone();
        }

        JsonElement structuredContent = JsonSerializer.SerializeToElement(
            new JsonObject { ["error"] = error }
        );
        return new CallToolResult
        {
            IsError = true,
            StructuredContent = structuredContent,
            Content = [new TextContentBlock { Text = structuredContent.GetRawText() }],
        };
    }

    /// <summary>
    /// Determines whether an argument exception represents an argument binding failure.
    /// </summary>
    /// <param name="exception">the argument exception to inspect</param>
    /// <returns><c>true</c> when it is a binding failure; otherwise <c>false</c></returns>
    private static bool IsBindingFailure(ArgumentException exception) =>
        exception.ParamName is "arguments" or "arguments.Services";
}
