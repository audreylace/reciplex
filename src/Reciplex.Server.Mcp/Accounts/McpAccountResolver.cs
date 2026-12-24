using System.Security.Claims;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Resolves the local account targeted by an account-scoped workflow tool.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
public sealed class McpAccountResolver(
    IUsersService usersService,
    IStringIdProvider stringIdProvider
)
{
    /// <summary>
    /// Resolves an optional account key for the authenticated caller.
    /// </summary>
    /// <param name="user">the authenticated caller</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the resolved account</returns>
    public async Task<ResolvedAccount> ResolveAsync(
        ClaimsPrincipal user,
        string? account,
        CancellationToken cancellationToken
    )
    {
        (string authority, string subject) = user.RequireOpenIdConnectCredentials();
        if (account is not null)
        {
            if (stringIdProvider.AsLong(account) is not long accountId || accountId < 0)
            {
                throw McpToolException.NotFound("Account was not found.");
            }

            DatabaseResultVariant<
                SuccessResult<UserDao>,
                UserNotFoundResult,
                ForbiddenResult
            > authorization = await usersService.CheckAuthorizationAsync(
                authority,
                subject,
                accountId,
                cancellationToken
            );
            return authorization.Result switch
            {
                SuccessResult<UserDao> success => new ResolvedAccount(
                    success.Value.Id,
                    stringIdProvider.AsString(success.Value.Id),
                    success.Value.DisplayName
                ),
                UserNotFoundResult or ForbiddenResult => throw McpToolException.NotFound(
                    "Account was not found."
                ),
                _ => throw new InvalidOperationException(
                    "Unexpected account authorization result."
                ),
            };
        }

        List<UserDao> users = await usersService.GetUsersBySubjectAsync(
            authority,
            subject,
            cancellationToken
        );
        return users.Count switch
        {
            0 => throw McpToolException.AccountRequired(),
            1 => new ResolvedAccount(
                users[0].Id,
                stringIdProvider.AsString(users[0].Id),
                users[0].DisplayName
            ),
            _ => throw McpToolException.AccountAmbiguous(
                users.Select(userDao =>
                    (stringIdProvider.AsString(userDao.Id), userDao.DisplayName)
                )
            ),
        };
    }

    /// <summary>
    /// A resolved local account belonging to the caller.
    /// </summary>
    /// <param name="UserId">the internal user id</param>
    /// <param name="AccountKey">the opaque account key</param>
    /// <param name="DisplayName">the account display name</param>
    public sealed record ResolvedAccount(long UserId, string AccountKey, string DisplayName);
}
