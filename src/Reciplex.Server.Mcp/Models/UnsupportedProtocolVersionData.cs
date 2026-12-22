namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Additional error data returned when an MCP protocol version is unsupported.
/// </summary>
/// <param name="Supported">the MCP protocol versions supported by the server</param>
/// <param name="Requested">the protocol version requested by the client</param>
public sealed record class UnsupportedProtocolVersionData(
    IReadOnlyList<string> Supported,
    string Requested
);
