namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The result of a <c>tools/list</c> request.
/// </summary>
public sealed record class ListToolsResult : McpResult
{
    /// <summary>
    /// The tools advertised by the server.
    /// </summary>
    public IReadOnlyList<object> Tools { get; } = [];

    /// <summary>
    /// The number of milliseconds for which clients may cache this result.
    /// </summary>
    public int TtlMs { get; }

    /// <summary>
    /// The intended caching scope for this result.
    /// </summary>
    public string CacheScope { get; } = "private";
}
