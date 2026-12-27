using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Reciplex.Server.AccessControl.Authorization;

namespace Reciplex.Server.Mcp.Authorization;

/// <summary>
/// Authorizes MCP scope requirements against the caller's normalized scope claims.
/// </summary>
/// <param name="httpContextAccessor">accessor for recording required scopes on the request</param>
public sealed class McpScopeAuthorizationHandler(IHttpContextAccessor httpContextAccessor)
    : IAuthorizationHandler
{
    /// <inheritdoc />
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (!ScopeClaims.TryGetGrantedScopes(context.User, out HashSet<string> grantedScopes))
        {
            return Task.CompletedTask;
        }

        List<string> missingScopes = [];
        foreach (IAuthorizationRequirement requirement in context.Requirements)
        {
            // multiple IAuthorizationHandler run. This handler only care about the `McpScopeRequirement` attribute
            if (requirement is not McpScopeRequirement scopeRequirement)
            {
                continue;
            }

            if (grantedScopes.Contains(scopeRequirement.Scope))
            {
                context.Succeed(scopeRequirement);
            }
            else
            {
                // scopes are collected to populate the WWW-Authenticate http header
                missingScopes.Add(scopeRequirement.Scope);
            }
        }

        if (missingScopes.Count > 0)
        {
            // inject the scopes into an http context item for middleware to populate WWW-Authenticate header
            httpContextAccessor.HttpContext?.RecordRequiredScopesForChallenge([.. missingScopes]);
        }

        return Task.CompletedTask;
    }
}
