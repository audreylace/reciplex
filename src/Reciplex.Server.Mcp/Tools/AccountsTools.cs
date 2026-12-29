using System.ComponentModel;
using System.Security.Claims;
using FluentValidation;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for managing local accounts for the authenticated identity.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
[McpServerToolType]
public sealed class AccountsTools(
    IUsersService usersService,
    McpAccountResolver accountResolver,
    IStringIdProvider stringIdProvider
)
{
    /// <summary>
    /// Tool names for the account tools.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The tool name for listing the caller's local accounts.
        /// </summary>
        public const string ListMyAccounts = "list_my_accounts";

        /// <summary>
        /// The tool name for creating a local account.
        /// </summary>
        public const string CreateAccount = "create_account";

        /// <summary>
        /// The tool name for updating a local account.
        /// </summary>
        public const string UpdateAccount = "update_account";

        /// <summary>
        /// The tool name for deleting a local account.
        /// </summary>
        public const string DeleteAccount = "delete_account";
    }

    /// <summary>
    /// Lists local accounts belonging to the authenticated identity, with versions.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="ct">the cancellation token</param>
    /// <returns>the account summaries</returns>
    [McpServerTool(
        Name = ToolNames.ListMyAccounts,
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
        CancellationToken ct
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context);

        (string authority, string subject) = user.RequireOpenIdConnectCredentials();

        List<UserDao> users = await usersService.GetUsersBySubjectAsync(authority, subject, ct);

        return [.. users.Select(MapAccount)];
    }

    /// <summary>
    /// Creates a new local account for the authenticated identity.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="displayName">the account display name</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the created account summary</returns>
    [McpServerTool(
        Name = ToolNames.CreateAccount,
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
            SuccessResult<UserDao> success => MapAccount(success.Value),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected create account result."),
        };
    }

    /// <summary>
    /// Updates a local account's display name under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="version">the observed account version</param>
    /// <param name="displayName">the new display name</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated account summary</returns>
    [McpServerTool(
        Name = ToolNames.UpdateAccount,
        Title = "Update account",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.UsersRead, Scopes.UsersWrite)]
    [McpToolCategory(Category = McpToolCategories.Accounts)]
    [Description("Update a local account's display name under its observed version.")]
    public async Task<AccountSummary> UpdateAccountAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Observed account version.")] string version,
        [Description("New account display name (1-64 characters).")] string displayName,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "version", "displayName", "account");
        UpdateUserArgs args = await ValidateDisplayNameAsync(displayName, cancellationToken);
        VersionValidator.ValidateOrThrow(version);
        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > result = await usersService.UpdateUserAsync(
            resolvedAccount.UserId,
            version,
            args,
            cancellationToken
        );

        return result.Result switch
        {
            SuccessResult<UserDao> success => MapAccount(success.Value),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            UserNotFoundResult => throw McpToolException.NotFound("Account was not found."),
            ConflictResult conflict => throw await MapConflictAsync(
                resolvedAccount,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected update account result."),
        };
    }

    /// <summary>
    /// Queues a local account and its owned content for deletion.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="version">the observed account version</param>
    /// <param name="displayName">the current account display name</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolNames.DeleteAccount,
        Title = "Delete account",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.UsersRead, Scopes.UsersWrite)]
    [McpToolCategory(Category = McpToolCategories.Accounts)]
    [Description(
        "Queue a local account and its owned content for deletion; requires the account display name and observed version."
    )]
    public async Task DeleteAccountAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Observed account version.")] string version,
        [Description("Current account display name to confirm deletion.")] string displayName,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "version", "displayName", "account");
        VersionValidator.ValidateOrThrow(version);
        await ValidateDisplayNameAsync(displayName, cancellationToken);
        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );
        InlineValidator<string> displayNameMatchValidator = [];
        displayNameMatchValidator
            .RuleFor(value => value)
            .Equal(resolvedAccount.DisplayName)
            .WithMessage("Account display name does not match the resolved account.")
            .OverridePropertyName("displayName");
        McpArgumentValidator.ThrowFirstErrorIfInvalid(
            await displayNameMatchValidator.ValidateAsync(displayName, cancellationToken)
        );

        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> result =
            await usersService.QueueUserDeleteAsync(
                resolvedAccount.UserId,
                version,
                cancellationToken
            );

        switch (result.Result)
        {
            case EmptySuccessResult:
                return;
            case UserNotFoundResult:
                throw McpToolException.NotFound("Account was not found.");
            case ConflictResult conflict:
                throw await MapConflictAsync(resolvedAccount, conflict, cancellationToken);
            default:
                throw new InvalidOperationException("Unexpected delete account result.");
        }
    }

    /// <summary>
    /// Validates an account display name argument and returns the update arguments.
    /// </summary>
    /// <param name="displayName">the display name argument</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the validated update arguments</returns>
    private static async Task<UpdateUserArgs> ValidateDisplayNameAsync(
        string displayName,
        CancellationToken cancellationToken
    )
    {
        UpdateUserArgs args = new() { DisplayName = displayName };
        ValidationResult validation = await new UpdateUserArgsValidator().ValidateAsync(
            args,
            cancellationToken
        );
        McpArgumentValidator.ThrowFirstErrorIfInvalid(validation);
        return args;
    }

    /// <summary>
    /// Maps a stale account mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="resolvedAccount">the resolved account</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    private Task<McpToolException> MapConflictAsync(
        McpAccountResolver.ResolvedAccount resolvedAccount,
        ConflictResult conflict,
        CancellationToken cancellationToken
    ) =>
        McpConflictMapper.MapAsync(
            "account",
            resolvedAccount.AccountKey,
            "Account was not found.",
            conflict,
            async ct =>
            {
                DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> current =
                    await usersService.GetUserAsync(resolvedAccount.UserId, ct);
                return current.Result switch
                {
                    SuccessResult<UserDao> success => success.Value.ConcurrencyTag,
                    UserNotFoundResult => null,
                    _ => throw new InvalidOperationException("Unexpected get account result."),
                };
            },
            cancellationToken
        );

    /// <summary>
    /// Maps a user to its MCP account summary.
    /// </summary>
    /// <param name="user">the user domain object</param>
    /// <returns>the MCP account summary</returns>
    private AccountSummary MapAccount(UserDao user) =>
        new()
        {
            AccountKey = stringIdProvider.AsString(user.Id),
            DisplayName = user.DisplayName,
            Version = user.ConcurrencyTag,
        };
}
