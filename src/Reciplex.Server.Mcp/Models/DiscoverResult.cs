namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The result of a <c>server/discover</c> request.
/// </summary>
/// <param name="SupportedVersions">the MCP protocol versions supported by the server</param>
/// <param name="Capabilities">the server capabilities</param>
public sealed record class DiscoverResult(
    IReadOnlyList<string> SupportedVersions,
    ServerCapabilities Capabilities
) : McpResult
{
    /// <summary>
    /// The number of milliseconds for which clients may cache this result.
    /// </summary>
    public int TtlMs { get; }

    /// <summary>
    /// The intended caching scope for this result.
    /// </summary>
    public string CacheScope { get; } = "private";
}
