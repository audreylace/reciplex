using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Search;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Gateway tools for discovering and invoking permitted workflow tools.
/// </summary>
/// <param name="catalog">the tool catalog used to resolve visible workflow tools</param>
/// <param name="resultMapper">the mapper that converts tool failures to error results</param>
/// <param name="searchIndex">the search index used to match workflow tools</param>
[McpServerToolType]
public sealed class GatewayTools(
    McpToolCatalog catalog,
    McpToolResultMapper resultMapper,
    McpToolSearchIndex searchIndex
)
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The gateway tool name.
        /// </summary>
        public const string SearchTools = "search_tools";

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
    /// The default number of search matches when the caller omits the limit.
    /// </summary>
    private const int DefaultSearchLimit = 5;

    /// <summary>
    /// Searches permitted workflow tools by query text and optional category.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="query">optional search query text</param>
    /// <param name="category">optional category filter</param>
    /// <param name="limit">maximum matches from 1 to 10, default 5</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>a category overview or compact matching tool summaries</returns>
    [McpServerTool(
        Name = ToolNames.SearchTools,
        Title = "Search tools",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [McpGatewayTool]
    [Description(
        "Search workflow tools permitted for the current caller by query and category; with no query or category returns a category overview."
    )]
    public async Task<SearchToolsResult> SearchToolsAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Optional search query text (up to 200 characters).")] string? query = null,
        [Description(
            "Optional category filter: accounts, books, recipes, trash, discovery, or sharing."
        )]
            string? category = null,
        [Description("Maximum matches from 1 to 10; defaults to 5.")]
            int? limit = DefaultSearchLimit,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "query", "category", "limit");
        SearchToolsArgs searchArgs = new()
        {
            Query = query,
            Category = category,
            Limit = limit ?? DefaultSearchLimit,
        };
        McpArgumentValidator.ThrowFirstErrorIfInvalid(
            await new SearchToolsArgsValidator().ValidateAsync(searchArgs, cancellationToken)
        );

        string? effectiveQuery = string.IsNullOrWhiteSpace(searchArgs.Query)
            ? null
            : searchArgs.Query.Trim();
        if (effectiveQuery is null && searchArgs.Category is null)
        {
            IReadOnlyList<McpToolEntry> visible = await catalog.GetVisibleToolsAsync(
                context.User,
                null,
                context
            );
            Dictionary<string, int> counts = [];
            foreach (McpToolEntry entry in visible)
            {
                counts[entry.Metadata.Category] =
                    counts.GetValueOrDefault(entry.Metadata.Category) + 1;
            }

            List<ToolCategoryOverview> categories = [];
            foreach (string categoryName in McpToolCategories.All)
            {
                if (counts.TryGetValue(categoryName, out int toolCount) && toolCount > 0)
                {
                    categories.Add(
                        new ToolCategoryOverview
                        {
                            Name = categoryName,
                            Summary = McpToolCategories.GetSummary(categoryName),
                            ToolCount = toolCount,
                        }
                    );
                }
            }

            return new SearchToolsResult { Mode = "overview", Categories = categories };
        }

        IReadOnlyList<McpToolEntry> visibleEntries = await catalog.GetVisibleToolsAsync(
            context.User,
            searchArgs.Category,
            context
        );
        IReadOnlyList<McpToolEntry> rankedEntries;
        if (effectiveQuery is null)
        {
            rankedEntries = visibleEntries;
        }
        else
        {
            Dictionary<string, McpToolEntry> visibleByName = visibleEntries.ToDictionary(
                static entry => entry.Name,
                StringComparer.Ordinal
            );
            IReadOnlyList<string> matchedNames = await searchIndex.SearchAsync(
                effectiveQuery,
                visibleByName.Keys,
                cancellationToken
            );
            rankedEntries = [.. matchedNames.Select(name => visibleByName[name])];
        }

        bool hasMore = rankedEntries.Count > searchArgs.Limit;
        List<ToolSummary> matches =
        [
            .. rankedEntries
                .Take(searchArgs.Limit)
                .Select(static entry => new ToolSummary
                {
                    Name = entry.Name,
                    Category = entry.Metadata.Category,
                    Summary = entry.ProtocolTool.Description ?? string.Empty,
                    Annotations = entry.ProtocolTool.Annotations,
                }),
        ];
        return new SearchToolsResult
        {
            Mode = "matches",
            Matches = matches,
            HasMore = hasMore,
        };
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
            cancellationToken,
            recordMetrics: true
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
    public async Task<Page<ToolSummary>> ListToolsAsync(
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
        return new Page<ToolSummary> { Items = items, NextCursor = nextCursor };
    }
}
