using System.ComponentModel;
using System.Security.Claims;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Updates a local account's display name.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class UpdateAccountTool(
    IUsersService usersService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    AccountConflictMapper accountConflictMapper
)
{
    /// <summary>
    /// The tool name for updating a local account.
    /// </summary>
    public const string ToolName = "update_account";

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
        Name = ToolName,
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
        UpdateUserArgs args = new() { DisplayName = displayName };
        ValidationResult displayNameValidation = await new UpdateUserArgsValidator().ValidateAsync(
            args,
            cancellationToken
        );
        McpArgumentValidator.ThrowIfInvalid(displayNameValidation);
        McpArgumentValidator.ThrowIfInvalid(
            await new VersionValidator().ValidateAsync(version, cancellationToken)
        );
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
            SuccessResult<UserDao> success => new()
            {
                AccountKey = stringIdProvider.AsString(success.Value.Id),
                DisplayName = success.Value.DisplayName,
                Version = success.Value.ConcurrencyTag,
            },
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            UserNotFoundResult => throw McpToolException.NotFound("Account was not found."),
            ConflictResult conflict => throw await accountConflictMapper.MapAsync(
                resolvedAccount,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected update account result."),
        };
    }
}
