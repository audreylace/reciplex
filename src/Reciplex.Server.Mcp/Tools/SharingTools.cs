using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Sharing;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for managing recipe book sharing and access requests.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="sharingMapper">maps sharing domain data to MCP result shapes</param>
[McpServerToolType]
public sealed class SharingTools(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpSharingMapper sharingMapper
)
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The tool name for checking book access.
        /// </summary>
        public const string CheckBookAccess = "check_book_access";

        /// <summary>
        /// The tool name for requesting book access.
        /// </summary>
        public const string RequestBookAccess = "request_book_access";

        /// <summary>
        /// The tool name for withdrawing book access.
        /// </summary>
        public const string WithdrawBookAccess = "withdraw_book_access";

        /// <summary>
        /// The tool name for listing book access entries.
        /// </summary>
        public const string ListBookAccess = "list_book_access";

        /// <summary>
        /// The tool name for approving book access.
        /// </summary>
        public const string ApproveBookAccess = "approve_book_access";

        /// <summary>
        /// The tool name for denying book access.
        /// </summary>
        public const string DenyBookAccess = "deny_book_access";

        /// <summary>
        /// The tool name for revoking book access.
        /// </summary>
        public const string RevokeBookAccess = "revoke_book_access";
    }

    /// <summary>
    /// Number of attempts when a concurrent access mutation conflicts.
    /// </summary>
    private const int RetryAttempts = 5;

    /// <summary>
    /// Checks the resolved account's access status for a recipe book.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="shareKey">the optional share key from an invitation link</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the access status view</returns>
    [McpServerTool(
        Name = ToolNames.CheckBookAccess,
        Title = "Check book access",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.ShareRequestsRead)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "Check whether the resolved account has requested or been approved for access to a book, optionally matching a share key."
    )]
    public async Task<AccessStatusView> CheckBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Optional share key from a book invitation link.")] string? shareKey = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "shareKey", "account");
        if (shareKey is not null && string.IsNullOrWhiteSpace(shareKey))
        {
            throw McpToolException.Validation("Share key must not be empty.", "shareKey");
        }

        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult
        > result = await recipeBooksService.GetShareAccessStatusAsync(
            bookId,
            resolvedAccount.UserId,
            shareKey,
            cancellationToken
        );

        return result.Result switch
        {
            SuccessResult<RecipeBookAccessRequestStatus> success => sharingMapper.MapAccessStatus(
                success.Value
            ),
            NotFoundResult => throw McpToolException.NotFound("Book access was not found."),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected check book access result."),
        };
    }

    /// <summary>
    /// Requests access to a shared recipe book for the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="shareKey">the share key from the book invitation link</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the access status view</returns>
    [McpServerTool(
        Name = ToolNames.RequestBookAccess,
        Title = "Request book access",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.ShareRequestsWrite)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "Request access to a shared book using its share key; returns the current pending or approved status without duplicating requests."
    )]
    public async Task<AccessStatusView> RequestBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("The share key from a book invitation link.")] string shareKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "shareKey", "account");
        if (string.IsNullOrWhiteSpace(shareKey))
        {
            throw McpToolException.Validation("Share key must not be empty.", "shareKey");
        }

        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        for (int attempt = 0; attempt < RetryAttempts; attempt++)
        {
            DatabaseResultVariant<
                SuccessResult<RecipeBookAccessRequestStatus>,
                NotFoundResult,
                ValidationFailureResult,
                ConflictResult
            > result = await recipeBooksService.RequestShareAccessAsync(
                bookId,
                resolvedAccount.UserId,
                shareKey,
                cancellationToken
            );

            switch (result.Result)
            {
                case SuccessResult<RecipeBookAccessRequestStatus> success:
                    return sharingMapper.MapAccessStatus(success.Value);
                case NotFoundResult:
                    throw McpToolException.NotFound("Book or share link was not found.");
                case ValidationFailureResult failure:
                    throw McpArgumentValidator.ToValidationException(failure);
                case ConflictResult:
                    continue;
                default:
                    throw new InvalidOperationException("Unexpected request book access result.");
            }
        }

        throw McpToolException.Internal();
    }

    /// <summary>
    /// Withdraws the resolved account's access entry for a recipe book.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the withdrawal result</returns>
    [McpServerTool(
        Name = ToolNames.WithdrawBookAccess,
        Title = "Withdraw book access",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.ShareRequestsWrite)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "Withdraw the resolved account's pending request or approved access to a book immediately."
    )]
    public async Task<WithdrawBookAccessResult> WithdrawBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "account");
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        for (int attempt = 0; attempt < RetryAttempts; attempt++)
        {
            DatabaseResultVariant<
                EmptySuccessResult,
                NotFoundResult,
                ValidationFailureResult,
                ConflictResult
            > result = await recipeBooksService.WithdrawShareAccessAsync(
                bookId,
                resolvedAccount.UserId,
                cancellationToken
            );

            switch (result.Result)
            {
                case EmptySuccessResult:
                    return new WithdrawBookAccessResult
                    {
                        BookKey = stringIdProvider.AsString(bookId),
                        Withdrawn = true,
                    };
                case NotFoundResult:
                    throw McpToolException.NotFound("Book access was not found.");
                case ValidationFailureResult failure:
                    throw McpArgumentValidator.ToValidationException(failure);
                case ConflictResult:
                    continue;
                default:
                    throw new InvalidOperationException("Unexpected withdraw book access result.");
            }
        }

        throw McpToolException.Internal();
    }

    /// <summary>
    /// The default page size when the caller omits the limit.
    /// </summary>
    private const int DefaultLimit = 25;

    /// <summary>
    /// The minimum allowed page size.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed page size.
    /// </summary>
    private const int MaxLimit = 100;

    /// <summary>
    /// Lists access entries for a recipe book in creation order.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="status">the optional status filter: pending, approved, or denied</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned collaborator key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the access entry page</returns>
    [McpServerTool(
        Name = ToolNames.ListBookAccess,
        Title = "List book access",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BookAccessManage)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "List a book's access entries in creation order, optionally filtered by status, for owners who can manage access."
    )]
    public async Task<Page<AccessEntry>> ListBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Optional status filter: pending, approved, or denied.")]
            string? status = null,
        [Description("Page size from 1 to 100; defaults to 25.")] int? limit = DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "status",
            "limit",
            "cursor",
            "account"
        );
        if (status is not null && status is not ("pending" or "approved" or "denied"))
        {
            throw McpToolException.Validation(
                "Status must be pending, approved, or denied.",
                "status"
            );
        }

        int effectiveLimit = limit ?? DefaultLimit;
        if (effectiveLimit is < MinLimit or > MaxLimit)
        {
            throw McpToolException.Validation(
                $"Limit must be between {MinLimit} and {MaxLimit}.",
                "limit"
            );
        }

        long? afterCursor = null;
        if (cursor is not null)
        {
            if (string.IsNullOrWhiteSpace(cursor))
            {
                throw McpToolException.Validation("Cursor must not be empty.", "cursor");
            }

            if (stringIdProvider.AsNonNegativeLong(cursor) is not long decodedUserId)
            {
                throw McpToolException.Validation("Cursor is invalid.", "cursor");
            }

            afterCursor = decodedUserId;
        }

        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = await recipeBooksService.ListUsersWithShareAccess(
            bookId,
            resolvedAccount.UserId,
            cancellationToken
        );

        switch (result.Result)
        {
            case SuccessResult<List<RecipeBookUserPermissionsDao>> success:
                List<RecipeBookUserPermissionsDao> entries = success.Value;
                int startIndex = 0;
                if (afterCursor is long cursorValue)
                {
                    int cursorIndex = entries.FindIndex(entry => entry.UserId == cursorValue);
                    if (cursorIndex < 0)
                    {
                        cursorIndex = entries.FindIndex(entry => entry.Id == cursorValue);
                    }

                    if (cursorIndex < 0)
                    {
                        throw McpToolException.Validation("Cursor is invalid.", "cursor");
                    }

                    startIndex = cursorIndex + 1;
                }

                List<AccessEntry> pageItems = [];
                bool hasMore = false;
                for (int index = startIndex; index < entries.Count; index++)
                {
                    RecipeBookUserPermissionsDao entry = entries[index];
                    if (status is not null && McpSharingMapper.MapEntryStatus(entry) != status)
                    {
                        continue;
                    }

                    if (pageItems.Count == effectiveLimit)
                    {
                        hasMore = true;
                        break;
                    }

                    pageItems.Add(sharingMapper.MapAccessEntry(entry));
                }

                return new Page<AccessEntry>
                {
                    Items = pageItems,
                    NextCursor = hasMore ? pageItems[^1].CollaboratorKey : null,
                };
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden(
                    "You do not have permission to manage access to this book."
                );
            default:
                throw new InvalidOperationException("Unexpected list book access result.");
        }
    }

    /// <summary>
    /// Approves or updates a collaborator's access entry for a recipe book.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="collaboratorKey">the opaque collaborator account key</param>
    /// <param name="permission">the permission to grant: view or edit</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated access entry</returns>
    [McpServerTool(
        Name = ToolNames.ApproveBookAccess,
        Title = "Approve book access",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BookAccessManage)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "Approve, re-approve, or change the permission of an existing access entry for a book."
    )]
    public async Task<AccessEntry> ApproveBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("The opaque collaborator account key.")] string collaboratorKey,
        [Description("Permission to grant: view or edit.")] string permission,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "collaboratorKey",
            "permission",
            "account"
        );
        if (permission is not ("view" or "edit"))
        {
            throw McpToolException.Validation("Permission must be view or edit.", "permission");
        }

        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        if (stringIdProvider.AsNonNegativeLong(collaboratorKey) is not long collaboratorId)
        {
            throw McpToolException.NotFound("Access entry was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        for (int attempt = 0; attempt < RetryAttempts; attempt++)
        {
            DatabaseResultVariant<
                SuccessResult<RecipeBookUserPermissionsDao>,
                NotFoundResult,
                ForbiddenResult,
                ConflictResult
            > result = await recipeBooksService.ApproveShareAccessAsync(
                bookId,
                resolvedAccount.UserId,
                collaboratorId,
                permission == "edit",
                cancellationToken
            );

            switch (result.Result)
            {
                case SuccessResult<RecipeBookUserPermissionsDao> success:
                    return sharingMapper.MapAccessEntry(success.Value);
                case NotFoundResult:
                    throw McpToolException.NotFound("Access entry was not found.");
                case ForbiddenResult:
                    throw McpToolException.Forbidden(
                        "You do not have permission to manage access to this book."
                    );
                case ConflictResult:
                    continue;
                default:
                    throw new InvalidOperationException("Unexpected approve book access result.");
            }
        }

        throw McpToolException.Internal();
    }

    /// <summary>
    /// Denies a collaborator's access entry for a recipe book.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="collaboratorKey">the opaque collaborator account key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated access entry</returns>
    [McpServerTool(
        Name = ToolNames.DenyBookAccess,
        Title = "Deny book access",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BookAccessManage)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description(
        "Deny an existing access entry for a book while keeping it so the collaborator cannot resubmit."
    )]
    public async Task<AccessEntry> DenyBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("The opaque collaborator account key.")] string collaboratorKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "collaboratorKey",
            "account"
        );
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        if (stringIdProvider.AsNonNegativeLong(collaboratorKey) is not long collaboratorId)
        {
            throw McpToolException.NotFound("Access entry was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        for (int attempt = 0; attempt < RetryAttempts; attempt++)
        {
            DatabaseResultVariant<
                SuccessResult<RecipeBookUserPermissionsDao>,
                NotFoundResult,
                ForbiddenResult,
                ConflictResult
            > result = await recipeBooksService.DenyShareAccessAsync(
                bookId,
                resolvedAccount.UserId,
                collaboratorId,
                cancellationToken
            );

            switch (result.Result)
            {
                case SuccessResult<RecipeBookUserPermissionsDao> success:
                    return sharingMapper.MapAccessEntry(success.Value);
                case NotFoundResult:
                    throw McpToolException.NotFound("Access entry was not found.");
                case ForbiddenResult:
                    throw McpToolException.Forbidden(
                        "You do not have permission to manage access to this book."
                    );
                case ConflictResult:
                    continue;
                default:
                    throw new InvalidOperationException("Unexpected deny book access result.");
            }
        }

        throw McpToolException.Internal();
    }

    /// <summary>
    /// Revokes a collaborator's access entry for a recipe book.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="collaboratorKey">the opaque collaborator account key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the revocation result</returns>
    [McpServerTool(
        Name = ToolNames.RevokeBookAccess,
        Title = "Revoke book access",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BookAccessManage)]
    [McpToolCategory(Category = McpToolCategories.Sharing)]
    [Description("Revoke and remove any access entry for a collaborator on a book immediately.")]
    public async Task<RevokeBookAccessResult> RevokeBookAccessAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("The opaque collaborator account key.")] string collaboratorKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "collaboratorKey",
            "account"
        );
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        if (stringIdProvider.AsNonNegativeLong(collaboratorKey) is not long collaboratorId)
        {
            throw McpToolException.NotFound("Access entry was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        for (int attempt = 0; attempt < RetryAttempts; attempt++)
        {
            DatabaseResultVariant<
                EmptySuccessResult,
                NotFoundResult,
                ForbiddenResult,
                ConflictResult
            > result = await recipeBooksService.RevokeShareAccessAsync(
                bookId,
                resolvedAccount.UserId,
                collaboratorId,
                cancellationToken
            );

            switch (result.Result)
            {
                case EmptySuccessResult:
                    return new RevokeBookAccessResult
                    {
                        BookKey = stringIdProvider.AsString(bookId),
                        CollaboratorKey = stringIdProvider.AsString(collaboratorId),
                        Status = "revoked",
                    };
                case NotFoundResult:
                    throw McpToolException.NotFound("Access entry was not found.");
                case ForbiddenResult:
                    throw McpToolException.Forbidden(
                        "You do not have permission to manage access to this book."
                    );
                case ConflictResult:
                    continue;
                default:
                    throw new InvalidOperationException("Unexpected revoke book access result.");
            }
        }

        throw McpToolException.Internal();
    }
}
