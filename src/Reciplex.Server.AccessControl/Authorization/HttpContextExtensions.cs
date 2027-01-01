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
    ) => context.User.OpenIdConnectCredentials();

    /// <summary>
    /// Gets credentials via <see cref="OpenIdConnectCredentials"/> throwing if they are not present
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <returns>the user's credentials</returns>
    /// <exception cref="InvalidOperationException">thrown if the credentials are missing from the request</exception>
    public static (string Authority, string Subject) RequireOpenIdConnectCredentials(
        this HttpContext context
    ) => context.User.RequireOpenIdConnectCredentials();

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

        if (!ScopeClaims.TryGetGrantedScopes(context.User, out HashSet<string> grantedScopes))
        {
            return RequestAccessResult.Denied;
        }

        if (requiredScopes.All(grantedScopes.Contains))
        {
            return RequestAccessResult.Allowed;
        }

        context.RecordRequiredScopesForChallenge(requiredScopes);
        return RequestAccessResult.MissingScope;
    }

    /// <summary>
    /// Records the scopes required by a failed scope check for this request
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="requiredScopes">the scopes required by the operation</param>
    public static void RecordRequiredScopesForChallenge(
        this HttpContext context,
        params string[] requiredScopes
    )
    {
        string[] scopes =
        [
            .. requiredScopes
                .Where(static scope => !string.IsNullOrWhiteSpace(scope))
                .Distinct(StringComparer.Ordinal),
        ];

        if (scopes.Length == 0)
        {
            context.Items.Remove(RequiredScopesItemKey);
            return;
        }

        context.Items[RequiredScopesItemKey] = scopes;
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
    public static Task<RequestAccessResult> RequestHasAccessToUserKey(
        this HttpContext context,
        long userId,
        string requiredScope,
        CancellationToken ct
    ) => context.RequestHasAccessToUserKey(userId, [requiredScope], ct);

    /// <summary>
    /// Checks if the request credentials grant all <paramref name="requiredScopes"/> and access to <paramref name="userId"/>
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="userId">the requested user id</param>
    /// <param name="requiredScopes">the scopes required by the operation</param>
    /// <param name="ct">cancellation token</param>
    /// <returns>result of the check</returns>
    public static async Task<RequestAccessResult> RequestHasAccessToUserKey(
        this HttpContext context,
        long userId,
        IReadOnlyCollection<string> requiredScopes,
        CancellationToken ct
    )
    {
        RequestAccessResult scopeResult = context.RequestHasRequiredScopes([.. requiredScopes]);
        if (scopeResult != RequestAccessResult.Allowed)
        {
            return scopeResult;
        }

        return await context.CheckUserAccessAsync(userId, ct)
            ? RequestAccessResult.Allowed
            : RequestAccessResult.Denied;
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
