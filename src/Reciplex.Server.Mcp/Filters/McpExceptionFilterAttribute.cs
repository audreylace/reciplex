using Microsoft.AspNetCore.Mvc;

namespace Reciplex.Server.Mcp.Filters;

/// <summary>
/// Applies <see cref="McpExceptionFilter"/> to an endpoint.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpExceptionFilterAttribute() : TypeFilterAttribute(typeof(McpExceptionFilter));
