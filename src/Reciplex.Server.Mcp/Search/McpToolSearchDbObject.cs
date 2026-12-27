namespace Reciplex.Server.Mcp.Search;

/// <summary>
/// One indexed workflow tool in the in-memory MCP tool search database.
/// </summary>
public sealed class McpToolSearchDbObject
{
    /// <summary>
    /// The primary key.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// The workflow tool name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// The workflow tool category.
    /// </summary>
    public required string Category { get; set; }

    /// <summary>
    /// The SDK tool description.
    /// </summary>
    public required string Summary { get; set; }
}
