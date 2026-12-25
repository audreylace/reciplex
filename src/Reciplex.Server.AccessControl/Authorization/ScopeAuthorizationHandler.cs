using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Reciplex.Server.AccessControl.Authorization;

/// <summary>
/// Authorizes scope requirements against the caller's normalized scope claims.
/// </summary>
/// <param name="httpContextAccessor">accessor for recording required scopes on the request</param>
public sealed class ScopeAuthorizationHandler(IHttpContextAccessor httpContextAccessor)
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
            if (requirement is not ScopeRequirement scopeRequirement)
            {
                continue;
            }

            if (grantedScopes.Contains(scopeRequirement.Scope))
            {
                context.Succeed(scopeRequirement);
            }
            else
            {
                missingScopes.Add(scopeRequirement.Scope);
            }
        }

        if (missingScopes.Count > 0)
        {
            httpContextAccessor.HttpContext?.RecordRequiredScopesForChallenge([.. missingScopes]);
        }

        return Task.CompletedTask;
    }
}
