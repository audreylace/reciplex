namespace Reciplex.Server.Mcp.Discovery;

/// <summary>
/// Arguments for searching recipes and books.
/// </summary>
public sealed class SearchLibraryArgs
{
    /// <summary>
    /// The non-blank search query.
    /// </summary>
    public required string Query { get; init; }

    /// <summary>
    /// Optional book keys restricting the search.
    /// </summary>
    public string[]? BookKeys { get; init; }

    /// <summary>
    /// Optional result kinds restricting the search.
    /// </summary>
    public string[]? Kinds { get; init; }

    /// <summary>
    /// The page size.
    /// </summary>
    public required int Limit { get; init; }

    /// <summary>
    /// The search offset.
    /// </summary>
    public required int Offset { get; init; }
}
