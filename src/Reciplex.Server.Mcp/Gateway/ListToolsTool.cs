using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Lists permitted workflow tools as compact summaries.
/// </summary>
/// <param name="catalog">the tool catalog used to resolve visible workflow tools</param>
[McpServerToolType]
public sealed class ListToolsTool(McpToolCatalog catalog)
{
    /// <summary>
    /// The gateway tool name.
    /// </summary>
    public const string ToolName = "list_tools";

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
        Name = ToolName,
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
