using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Creates local accounts for the authenticated identity.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
[McpServerToolType]
public sealed class CreateAccountTool(
    IUsersService usersService,
    IStringIdProvider stringIdProvider
)
{
    /// <summary>
    /// The tool name for creating a local account.
    /// </summary>
    public const string ToolName = "create_account";

    /// <summary>
    /// Creates a new local account for the authenticated identity.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="displayName">the account display name</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the created account summary</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Create account",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.UsersRead, Scopes.UsersWrite)]
    [McpToolCategory(Category = McpToolCategories.Accounts)]
    [Description("Create a new account for the authenticated identity.")]
    public async Task<AccountSummary> CreateAccountAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Account display name (1-64 characters).")] string displayName,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "displayName");

        (string authority, string subject) = user.RequireOpenIdConnectCredentials();
        CreateUserArgs args = new()
        {
            DisplayName = displayName,
            Authority = authority,
            Subject = subject,
        };

        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> result =
            await usersService.CreateUserAsync(args, cancellationToken);

        return result.Result switch
        {
            SuccessResult<UserDao> success => new()
            {
                AccountKey = stringIdProvider.AsString(success.Value.Id),
                DisplayName = success.Value.DisplayName,
                Version = success.Value.ConcurrencyTag,
            },
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected create account result."),
        };
    }
}
