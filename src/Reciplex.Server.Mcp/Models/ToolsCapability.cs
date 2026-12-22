namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Describes the MCP tools capability.
/// </summary>
/// <param name="ListChanged">whether the server emits tool list change notifications</param>
public sealed record class ToolsCapability(bool ListChanged);
