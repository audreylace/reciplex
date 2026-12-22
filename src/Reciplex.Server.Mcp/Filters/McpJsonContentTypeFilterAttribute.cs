using Microsoft.AspNetCore.Mvc;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Applies <see cref="McpJsonContentTypeFilter"/> to an endpoint.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpJsonContentTypeFilterAttribute()
    : TypeFilterAttribute(typeof(McpJsonContentTypeFilter));
