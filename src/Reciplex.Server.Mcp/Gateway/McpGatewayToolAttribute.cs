namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Marks an SDK tool as part of the top-level gateway surface.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class McpGatewayToolAttribute : Attribute { }
