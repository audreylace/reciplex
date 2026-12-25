using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Gateway tools for discovering and invoking permitted workflow tools.
/// </summary>
/// <param name="catalog">the tool catalog used to resolve visible workflow tools</param>
/// <param name="resultMapper">the mapper that converts tool failures to error results</param>
[McpServerToolType]
public sealed class GatewayTools(McpToolCatalog catalog, McpToolResultMapper resultMapper)
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The gateway tool name.
        /// </summary>
        public const string GetTool = "get_tool";

        /// <summary>
        /// The gateway tool name.
        /// </summary>
        public const string InvokeTool = "invoke_tool";

        /// <summary>
        /// The gateway tool name.
        /// </summary>
        public const string ListTools = "list_tools";
    }

    /// <summary>
    /// Loads one permitted workflow tool's full SDK descriptor.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="name">the workflow tool name</param>
    /// <returns>the tool descriptor</returns>
    [McpServerTool(
        Name = ToolNames.GetTool,
        Title = "Get tool",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [McpGatewayTool]
    [Description(
        "Load a permitted workflow tool's full descriptor, including input schema, output schema, and annotations."
    )]
    public async Task<ToolDescriptorResponse> GetToolAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Workflow tool name.")] string name,
        CancellationToken cancellationToken
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "name");
        if (name is null)
        {
            throw McpToolException.Validation("Tool name is required.", "name");
        }

        McpToolEntry entry = await catalog.RequireVisibleAsync(context.User, name, context);
        Tool protocolTool = entry.ProtocolTool;
        return new ToolDescriptorResponse
        {
            Name = protocolTool.Name,
            Category = entry.Metadata.Category,
            Title = protocolTool.Title,
            Description = protocolTool.Description,
            InputSchema = protocolTool.InputSchema,
            OutputSchema = protocolTool.OutputSchema,
            Annotations = protocolTool.Annotations,
        };
    }

    /// <summary>
    /// Invokes one permitted workflow tool and returns its result unchanged.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="name">the workflow tool name</param>
    /// <param name="arguments">the raw target tool arguments</param>
    /// <returns>the target tool result unchanged</returns>
    [McpServerTool(
        Name = ToolNames.InvokeTool,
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

    /// <summary>
    /// The default page size when the caller omits the limit.
    /// </summary>
    private const int DefaultLimit = 25;

    /// <summary>
    /// The minimum allowed page size.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed page size.
    /// </summary>
    private const int MaxLimit = 50;

    /// <summary>
    /// Lists permitted workflow tools as compact summaries.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="category">optional category filter</param>
    /// <param name="limit">page size from 1 to 50, default 25</param>
    /// <param name="cursor">continuation token from the last returned tool name</param>
    /// <returns>the tool summary page</returns>
    [McpServerTool(
        Name = ToolNames.ListTools,
        Title = "List tools",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [McpGatewayTool]
    [Description(
        "List all workflow tools permitted for the current caller without searching; returns compact summaries with pagination and no schemas."
    )]
    public async Task<ToolListPage> ListToolsAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Optional category filter.")] string? category = null,
        [Description("Page size from 1 to 50; defaults to 25.")] int? limit = DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "category", "limit", "cursor");

        if (category is not null && !McpToolCategories.IsKnown(category))
        {
            throw McpToolException.Validation("Unknown category.", "category");
        }

        int effectiveLimit = limit ?? DefaultLimit;
        if (effectiveLimit is < MinLimit or > MaxLimit)
        {
            throw McpToolException.Validation(
                $"Limit must be between {MinLimit} and {MaxLimit}.",
                "limit"
            );
        }

        if (cursor is not null && string.IsNullOrWhiteSpace(cursor))
        {
            throw McpToolException.Validation("Cursor must not be empty.", "cursor");
        }

        IReadOnlyList<McpToolEntry> visible = await catalog.GetVisibleToolsAsync(
            context.User,
            category,
            context
        );

        int startIndex = 0;
        if (cursor is not null)
        {
            while (
                startIndex < visible.Count
                && string.CompareOrdinal(visible[startIndex].Name, cursor) <= 0
            )
            {
                startIndex++;
            }
        }

        List<ToolSummary> items =
        [
            .. visible
                .Skip(startIndex)
                .Take(effectiveLimit)
                .Select(entry => new ToolSummary
                {
                    Name = entry.Name,
                    Category = entry.Metadata.Category,
                    Summary = entry.ProtocolTool.Description ?? string.Empty,
                    Annotations = entry.ProtocolTool.Annotations,
                }),
        ];

        string? nextCursor = startIndex + items.Count < visible.Count ? items[^1].Name : null;
        return new ToolListPage { Items = items, NextCursor = nextCursor };
    }
}
