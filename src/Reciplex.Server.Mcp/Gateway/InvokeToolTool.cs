using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Invokes one permitted workflow tool and returns its result unchanged.
/// </summary>
/// <param name="catalog">the tool catalog used to resolve visible workflow tools</param>
/// <param name="resultMapper">the mapper that converts tool failures to error results</param>
[McpServerToolType]
public sealed class InvokeToolTool(McpToolCatalog catalog, McpToolResultMapper resultMapper)
{
    /// <summary>
    /// The gateway tool name.
    /// </summary>
    public const string ToolName = "invoke_tool";

    /// <summary>
    /// Invokes one permitted workflow tool and returns its result unchanged.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="name">the workflow tool name</param>
    /// <param name="arguments">the raw target tool arguments</param>
    /// <returns>the target tool result unchanged</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Invoke tool",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [McpGatewayTool]
    [Description(
        "Invoke a workflow tool by name with arguments validated against its schema; returns that tool's result or error unchanged."
    )]
    public async Task<CallToolResult> InvokeToolAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Workflow tool name.")] string name,
        [Description("Arguments object for the target workflow tool.")]
            Dictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "name", "arguments");
        if (name is null)
        {
            throw McpToolException.Validation("Tool name is required.", "name");
        }

        if (arguments is null)
        {
            throw McpToolException.Validation("Arguments must be an object.", "arguments");
        }

        McpToolEntry entry = await catalog.RequireVisibleAsync(context.User, name, context);

        CallToolRequestParams targetParams = new()
        {
            Name = entry.Name,
            Arguments = arguments,
            Meta = context.Params?.Meta,
        };
        RequestContext<CallToolRequestParams> targetContext = new(
            context.Server,
            context.JsonRpcRequest,
            targetParams
        )
        {
            Services = context.Services,
            MatchedPrimitive = entry.Tool,
        };

        return await resultMapper.ExecuteAsync(
            () => entry.Tool.InvokeAsync(targetContext, cancellationToken),
            entry.Name,
            cancellationToken
        );
    }
}
