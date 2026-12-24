using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Maps stale account mutations to version-conflict tool errors.
/// </summary>
/// <param name="usersService">the user domain service</param>
public sealed class AccountConflictMapper(IUsersService usersService)
{
    /// <summary>
    /// Maps a stale account mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="resolvedAccount">the resolved account</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    public async Task<McpToolException> MapAsync(
        McpAccountResolver.ResolvedAccount resolvedAccount,
        ConflictResult conflict,
        CancellationToken cancellationToken
    )
    {
        if (conflict.CurrentConcurrencyTag is { } currentConcurrencyTag)
        {
            return McpToolException.VersionConflict(
                "account",
                resolvedAccount.AccountKey,
                currentConcurrencyTag
            );
        }

        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> current =
            await usersService.GetUserAsync(resolvedAccount.UserId, cancellationToken);
        return current.Result switch
        {
            SuccessResult<UserDao> success => McpToolException.VersionConflict(
                "account",
                resolvedAccount.AccountKey,
                success.Value.ConcurrencyTag
            ),
            UserNotFoundResult => McpToolException.NotFound("Account was not found."),
            _ => throw new InvalidOperationException("Unexpected get account result."),
        };
    }
}
