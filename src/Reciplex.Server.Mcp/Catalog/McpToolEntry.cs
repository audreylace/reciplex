using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// One SDK-registered workflow tool in the catalog.
/// </summary>
/// <param name="Tool">the SDK tool instance</param>
/// <param name="Metadata">the Reciplex catalog metadata</param>
public sealed record McpToolEntry(McpServerTool Tool, McpToolMetadataAttribute Metadata)
{
    /// <summary>
    /// The SDK protocol descriptor.
    /// </summary>
    public Tool ProtocolTool => Tool.ProtocolTool;

    /// <summary>
    /// The tool name.
    /// </summary>
    public string Name => ProtocolTool.Name;
}
