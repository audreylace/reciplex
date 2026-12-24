using System.ComponentModel;
using System.Security.Claims;
using FluentValidation;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Queues a local account for deletion.
/// </summary>
/// <param name="usersService">the user domain service</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class DeleteAccountTool(
    IUsersService usersService,
    McpAccountResolver accountResolver,
    AccountConflictMapper accountConflictMapper
)
{
    /// <summary>
    /// The tool name for deleting a local account.
    /// </summary>
    public const string ToolName = "delete_account";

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
        Name = ToolName,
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
        McpArgumentValidator.ThrowIfInvalid(
            await new VersionValidator().ValidateAsync(version, cancellationToken)
        );
        UpdateUserArgs displayNameArgs = new() { DisplayName = displayName };
        McpArgumentValidator.ThrowIfInvalid(
            await new UpdateUserArgsValidator().ValidateAsync(displayNameArgs, cancellationToken)
        );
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
        McpArgumentValidator.ThrowIfInvalid(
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
                throw await accountConflictMapper.MapAsync(
                    resolvedAccount,
                    conflict,
                    cancellationToken
                );
            default:
                throw new InvalidOperationException("Unexpected delete account result.");
        }
    }
}
