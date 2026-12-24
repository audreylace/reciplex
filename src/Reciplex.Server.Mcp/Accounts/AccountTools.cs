using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Workflow tools for managing the caller's local accounts.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
[McpServerToolType]
public sealed class AccountTools(IUsersService usersService, IStringIdProvider stringIdProvider)
{
    /// <summary>
    /// The tool name for listing the caller's local accounts.
    /// </summary>
    public const string ListMyAccountsToolName = "list_my_accounts";

    /// <summary>
    /// Lists local accounts belonging to the authenticated identity, with versions.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the account summaries</returns>
    [McpServerTool(
        Name = ListMyAccountsToolName,
        Title = "List my accounts",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.UsersRead)]
    [McpToolCategory(Category = McpToolCategories.Accounts)]
    [Description(
        "List local accounts belonging to the authenticated identity, with versions. Accounts are returned oldest first; an empty list means no local account exists yet."
    )]
    public async Task<IReadOnlyList<AccountSummary>> ListMyAccountsAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context);

        (string authority, string subject) = user.RequireOpenIdConnectCredentials();
        List<UserDao> users = await usersService.GetUsersBySubjectAsync(
            authority,
            subject,
            cancellationToken
        );
        return
        [
            .. users.Select(userDao => new AccountSummary
            {
                AccountKey = stringIdProvider.AsString(userDao.Id),
                DisplayName = userDao.DisplayName,
                Version = userDao.ConcurrencyTag,
            }),
        ];
    }
}
