using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// SDK request filter that maps tool failures to stable error results.
/// </summary>
public static class McpToolErrorFilter
{
    /// <summary>
    /// Maps top-level tool failures to stable error tool results.
    /// </summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> MapToolErrors =>
        next =>
            async (context, cancellationToken) =>
            {
                ArgumentNullException.ThrowIfNull(context.Services);
                McpToolResultMapper resultMapper =
                    context.Services.GetRequiredService<McpToolResultMapper>();
                return await resultMapper.ExecuteAsync(
                    () => next.Invoke(context, cancellationToken),
                    context.Params?.Name ?? string.Empty,
                    cancellationToken
                );
            };
}
