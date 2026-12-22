using Microsoft.AspNetCore.Mvc;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Applies <see cref="McpAcceptHeaderFilter"/> to an endpoint.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpAcceptHeaderFilterAttribute : TypeFilterAttribute
{
    /// <summary>
    /// Creates the attribute.
    /// </summary>
    public McpAcceptHeaderFilterAttribute()
        : base(typeof(McpAcceptHeaderFilter))
    {
        Order = 1;
    }
}
