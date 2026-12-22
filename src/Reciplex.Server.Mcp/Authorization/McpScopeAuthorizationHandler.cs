using Microsoft.AspNetCore.Authorization;
using Reciplex.Server.AccessControl.Authorization;

namespace Reciplex.Server.Mcp.Authorization;

/// <summary>
/// Authorizes MCP scope requirements against the caller's normalized scope claims.
/// </summary>
public sealed class McpScopeAuthorizationHandler : IAuthorizationHandler
{
    /// <inheritdoc />
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (!ScopeClaims.TryGetGrantedScopes(context.User, out HashSet<string> grantedScopes))
        {
            return Task.CompletedTask;
        }

        foreach (IAuthorizationRequirement requirement in context.Requirements)
        {
            if (
                requirement is McpScopeRequirement scopeRequirement
                && grantedScopes.Contains(scopeRequirement.Scope)
            )
            {
                context.Succeed(scopeRequirement);
            }
        }

        return Task.CompletedTask;
    }
}
