namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Describes the capabilities advertised by an MCP server.
/// </summary>
/// <param name="Tools">the tools capability</param>
public sealed record class ServerCapabilities(ToolsCapability Tools);
