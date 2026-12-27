using ModelContextProtocol.Protocol;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Compact workflow tool summary returned by <c>list_tools</c>.
/// </summary>
public sealed class ToolSummary
{
    /// <summary>
    /// the tool name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// the catalog category
    /// </summary>
    public required string Category { get; init; }

    /// <summary>
    /// the SDK tool description
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// the SDK tool annotations
    /// </summary>
    public ToolAnnotations? Annotations { get; init; }
}
