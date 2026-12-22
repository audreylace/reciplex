using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;

namespace Reciplex.Server.AccessControl.Authorization;

/// <summary>
/// Static extension methods on <see cref="HttpContext"/> for working with
/// authentication and authorization.
/// </summary>
public static class HttpContextExtensions
{
    internal const string RequiredScopesItemKey = "Reciplex.RequiredScopes";

    /// <summary>
    /// Gets the user's OIDC credentials or null if there are none
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <returns>the user's authority and subject or null if the request does not have them</returns>
    public static (string Authority, string Subject)? OpenIdConnectCredentials(
        this HttpContext context
    )
    {
        ClaimsIdentity? identity = context.OpenIdConnectIdentity();
        if (identity is null)
        {
            return null;
        }

        string? authority = identity.FindFirst(JwtRegisteredClaimNames.Iss)?.Value;
        string? subject = identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        return (authority, subject);
    }

    /// <summary>
    /// Gets credentials via <see cref="OpenIdConnectCredentials"/> throwing if they are not present
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <returns>the user's credentials</returns>
    /// <exception cref="InvalidOperationException">thrown if the credentials are missing from the request</exception>
    public static (string Authority, string Subject) RequireOpenIdConnectCredentials(
        this HttpContext context
    )
    {
        var credentials =
            context.OpenIdConnectCredentials() ?? throw new InvalidOperationException();

        return credentials;
    }

    /// <summary>
    /// Checks if the authenticated request principal has all <paramref name="requiredScopes"/>
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="requiredScopes">the scopes required by the operation</param>
    /// <returns>the result of the scope check</returns>
    public static RequestAccessResult RequestHasRequiredScopes(
        this HttpContext context,
        params string[] requiredScopes
    )
    {
        if (requiredScopes.Length == 0 || requiredScopes.Any(string.IsNullOrWhiteSpace))
        {
            return RequestAccessResult.MissingScope;
        }

        ClaimsIdentity? identity = context.OpenIdConnectIdentity();
        if (identity is null)
        {
            return RequestAccessResult.Denied;
        }

        HashSet<string> grantedScopes = identity
            .FindAll(Scopes.ClaimType)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.Ordinal);

        if (requiredScopes.All(grantedScopes.Contains))
        {
            return RequestAccessResult.Allowed;
        }

        context.Items[RequiredScopesItemKey] = requiredScopes
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return RequestAccessResult.MissingScope;
    }

    /// <summary>
    /// Gets the scopes required by the failed scope check for this request
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <returns>the required scopes, if a scope check failed</returns>
    internal static string[]? RequiredScopesForChallenge(this HttpContext context)
    {
        return context.Items.TryGetValue(RequiredScopesItemKey, out object? value)
            ? value as string[]
            : null;
    }

    /// <summary>
    /// Checks if the request credentials grant <paramref name="requiredScope"/> and access to <paramref name="userId"/>
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="userId">the requested user id</param>
    /// <param name="requiredScope">the scope required by the operation</param>
    /// <param name="ct">cancellation token</param>
    /// <returns>result of the check</returns>
    public static async Task<RequestAccessResult> RequestHasAccessToUserKey(
        this HttpContext context,
        long userId,
        string requiredScope,
        CancellationToken ct
    )
    {
        RequestAccessResult scopeResult = context.RequestHasRequiredScopes(requiredScope);
        if (scopeResult != RequestAccessResult.Allowed)
        {
            return scopeResult;
        }

        return await context.CheckUserAccessAsync(userId, ct)
            ? RequestAccessResult.Allowed
            : RequestAccessResult.Denied;
    }

    private static ClaimsIdentity? OpenIdConnectIdentity(this HttpContext context)
    {
        var user = context.User;
        if (user is null)
        {
            return null;
        }

        return user.Identities.FirstOrDefault(identity =>
            !string.IsNullOrWhiteSpace(identity.FindFirst(JwtRegisteredClaimNames.Iss)?.Value)
            && !string.IsNullOrWhiteSpace(identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value)
        );
    }

    private static async Task<bool> CheckUserAccessAsync(
        this HttpContext context,
        long userId,
        CancellationToken ct
    )
    {
        (string authority, string subject) = context.RequireOpenIdConnectCredentials();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > userCheck = await context
            .RequestServices.GetRequiredService<IUsersService>()
            .CheckAuthorizationAsync(authority, subject, userId, ct);

        return userCheck.Result switch
        {
            SuccessResult<UserDao> => true,
            UserNotFoundResult or ForbiddenResult => false,
            _ => throw new NotImplementedException(),
        };
    }
}
