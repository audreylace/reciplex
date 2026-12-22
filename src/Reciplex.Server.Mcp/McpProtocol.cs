namespace Reciplex.Server.Mcp;

/// <summary>
/// MCP protocol constants and version support.
/// </summary>
public static class McpProtocol
{
    /// <summary>
    /// The MCP protocol version implemented by this server.
    /// </summary>
    public const string Version = "2026-07-28";

    /// <summary>
    /// Determines whether the given MCP protocol version is supported.
    /// </summary>
    /// <param name="version">the protocol version to check</param>
    /// <returns><c>true</c> when the version is supported; otherwise <c>false</c></returns>
    public static bool IsSupported(string version) =>
        string.Equals(version, Version, StringComparison.Ordinal);
}
