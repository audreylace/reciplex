namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Arguments for searching workflow tools.
/// </summary>
public sealed class SearchToolsArgs
{
    /// <summary>
    /// The optional search query.
    /// </summary>
    public string? Query { get; init; }

    /// <summary>
    /// The optional category filter.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// The maximum number of matches to return.
    /// </summary>
    public required int Limit { get; init; }
}
