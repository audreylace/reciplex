using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Loads one permitted workflow tool's full SDK descriptor.
/// </summary>
/// <param name="catalog">the tool catalog used to resolve visible workflow tools</param>
[McpServerToolType]
public sealed class GetToolTool(McpToolCatalog catalog)
{
    /// <summary>
    /// The gateway tool name.
    /// </summary>
    public const string ToolName = "get_tool";

    /// <summary>
    /// Loads one permitted workflow tool's full SDK descriptor.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <param name="name">the workflow tool name</param>
    /// <returns>the tool descriptor</returns>
    [McpServerTool(
        Name = ToolName,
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
}
