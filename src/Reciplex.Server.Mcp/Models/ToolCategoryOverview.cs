namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Compact category summary returned by <c>search_tools</c> in overview mode.
/// </summary>
public sealed class ToolCategoryOverview
{
    /// <summary>
    /// The category name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The category summary.
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// The number of permitted tools in the category.
    /// </summary>
    public required int ToolCount { get; init; }
}
