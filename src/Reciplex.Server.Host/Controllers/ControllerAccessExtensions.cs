using Microsoft.AspNetCore.Http;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl.Authorization;

namespace Reciplex.Server.Host.Controllers;

/// <summary>
/// Result of checking a user key and its request access.
/// </summary>
/// <param name="UserId">the decoded user id, or zero when the key is invalid</param>
/// <param name="Access">the access check result; invalid keys are reported as denied</param>
internal readonly record struct UserAccessResult(long UserId, RequestAccessResult Access);

/// <summary>
/// Shared request access helpers for Host controllers.
/// </summary>
internal static class ControllerAccessExtensions
{
    /// <summary>
    /// Decodes a user key and checks the request's access to that user.
    /// </summary>
    /// <param name="context">the current HTTP context</param>
    /// <param name="stringIdProvider">maps string keys to ids</param>
    /// <param name="userKey">the user key from the request</param>
    /// <param name="requiredScope">the scope required by the operation</param>
    /// <param name="ct">the cancellation token</param>
    /// <returns>the decoded user id and access check result</returns>
    public static Task<UserAccessResult> CheckUserAccessAsync(
        this HttpContext context,
        IStringIdProvider stringIdProvider,
        string userKey,
        string requiredScope,
        CancellationToken ct
    ) => context.CheckUserAccessAsync(stringIdProvider, userKey, [requiredScope], ct);

    /// <summary>
    /// Decodes a user key and checks the request's access to that user for all required scopes.
    /// </summary>
    /// <param name="context">the current HTTP context</param>
    /// <param name="stringIdProvider">maps string keys to ids</param>
    /// <param name="userKey">the user key from the request</param>
    /// <param name="requiredScopes">the scopes required by the operation</param>
    /// <param name="ct">the cancellation token</param>
    /// <returns>the decoded user id and access check result</returns>
    public static async Task<UserAccessResult> CheckUserAccessAsync(
        this HttpContext context,
        IStringIdProvider stringIdProvider,
        string userKey,
        IReadOnlyCollection<string> requiredScopes,
        CancellationToken ct
    )
    {
        if (stringIdProvider.AsNonNegativeLong(userKey) is not long userId)
        {
            return new UserAccessResult(0, RequestAccessResult.Denied);
        }

        RequestAccessResult access = await context.RequestHasAccessToUserKey(
            userId,
            requiredScopes,
            ct
        );
        return new UserAccessResult(userId, access);
    }
}
