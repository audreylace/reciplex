namespace Reciplex.Server.Mcp.Options;

/// <summary>
/// MCP server implementation metadata.
/// </summary>
public sealed class McpServerInfoOptions
{
    /// <summary>
    /// Section path
    /// </summary>
    public const string SectionPath = "Reciplex:Mcp";

    /// <summary>
    /// Server implementation name.
    /// </summary>
    public string Name { get; set; } = "Reciplex";

    /// <summary>
    /// Human-readable server title.
    /// </summary>
    public string Title { get; set; } = "Reciplex";

    /// <summary>
    /// Human-readable server description.
    /// </summary>
    public string Description { get; set; } =
        "Recipe-book, recipe authoring, sharing, and library search server.";

    /// <summary>
    /// Optional server instructions override; falls back to the embedded instructions.
    /// </summary>
    public string? Instructions { get; set; }
}
