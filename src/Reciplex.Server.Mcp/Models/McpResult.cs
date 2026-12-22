namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// Common fields for MCP results.
/// </summary>
public abstract record class McpResult
{
    /// <summary>
    /// The result type; <c>complete</c> indicates the request produced a final result.
    /// </summary>
    public string ResultType { get; } = "complete";
}
