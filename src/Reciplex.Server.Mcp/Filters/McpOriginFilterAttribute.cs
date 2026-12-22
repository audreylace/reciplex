using Microsoft.AspNetCore.Mvc;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Applies <see cref="McpOriginFilter"/> to an endpoint.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpOriginFilterAttribute() : TypeFilterAttribute(typeof(McpOriginFilter));
