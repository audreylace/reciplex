using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// SDK tools that form the default gateway surface.
/// </summary>
[McpServerToolType]
public sealed class McpGatewayTools(McpToolCatalog catalog, McpToolResultMapper resultMapper)
{
    public const string ListToolsName = "list_tools";
    public const string GetToolName = "get_tool";
    public const string InvokeToolName = "invoke_tool";

    private const int DefaultLimit = 25;
    private const int MinLimit = 1;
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
        Name = ListToolsName,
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
        RejectUnknownArguments(context, "category", "limit", "cursor");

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
            context,
            cancellationToken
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

        List<ToolSummary> items = [];
        int end = Math.Min(visible.Count, startIndex + effectiveLimit);
        for (int index = startIndex; index < end; index++)
        {
            McpToolEntry entry = visible[index];
            items.Add(
                new ToolSummary(
                    entry.Name,
                    entry.Metadata.Category,
                    entry.Metadata.Summary,
                    entry.ProtocolTool.Annotations
                )
            );
        }

        string? nextCursor = end < visible.Count ? visible[end - 1].Name : null;
        return new ToolListPage(items, nextCursor);
    }

    /// <summary>
    /// Loads one permitted workflow tool's full SDK descriptor.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="name">the workflow tool name</param>
    /// <returns>the tool descriptor</returns>
    [McpServerTool(
        Name = GetToolName,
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
        RejectUnknownArguments(context, "name");
        if (name is null)
        {
            throw McpToolException.Validation("Tool name is required.", "name");
        }

        McpToolEntry entry = await catalog.RequireVisibleAsync(
            context.User,
            name,
            context,
            cancellationToken
        );
        Tool protocolTool = entry.ProtocolTool;
        return new ToolDescriptorResponse(
            protocolTool.Name,
            entry.Metadata.Category,
            protocolTool.Title,
            protocolTool.Description,
            protocolTool.InputSchema,
            protocolTool.OutputSchema,
            protocolTool.Annotations
        );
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
        Name = InvokeToolName,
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
        RejectUnknownArguments(context, "name", "arguments");
        if (name is null)
        {
            throw McpToolException.Validation("Tool name is required.", "name");
        }

        if (arguments is null)
        {
            throw McpToolException.Validation("Arguments must be an object.", "arguments");
        }

        McpToolEntry entry = await catalog.RequireVisibleAsync(
            context.User,
            name,
            context,
            cancellationToken
        );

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

    private static void RejectUnknownArguments(
        RequestContext<CallToolRequestParams> context,
        params string[] allowed
    )
    {
        IDictionary<string, JsonElement>? arguments = context.Params?.Arguments;
        if (arguments is null)
        {
            return;
        }

        foreach (string key in arguments.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw McpToolException.Validation($"Unknown argument '{key}'.", key);
            }
        }
    }
}
