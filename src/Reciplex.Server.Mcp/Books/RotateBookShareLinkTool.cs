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
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Books;

/// <summary>
/// Enables or rotates a recipe book's share link for the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="bookMapper">maps books to MCP result shapes</param>
/// <param name="conflictMapper">maps stale book mutations to tool errors</param>
[McpServerToolType]
public sealed class RotateBookShareLinkTool(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpBookMapper bookMapper,
    BookConflictMapper conflictMapper
)
{
    /// <summary>
    /// The tool name for rotating a recipe book share link.
    /// </summary>
    public const string ToolName = "rotate_book_share_link";

    /// <summary>
    /// Enables or rotates a recipe book's share link under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated book</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Rotate book share link",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description(
        "Enable or rotate a recipe book's share link under its observed version; previous share links stop working."
    )]
    public async Task<Book> RotateBookShareLinkAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Observed book version.")] string version,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "version", "account");
        McpArgumentValidator.ThrowIfInvalid(
            await new VersionValidator().ValidateAsync(version, cancellationToken)
        );
        if (stringIdProvider.AsLong(bookKey) is not long bookId || bookId < 0)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > updateResult = await recipeBooksService.UpdateShareKeyAsync(
            bookId,
            resolvedAccount.UserId,
            version,
            BookShareKeyUpdateKind.Regenerate,
            cancellationToken
        );

        return updateResult.Result switch
        {
            SuccessResult<RecipeBookDao> success => bookMapper.Map(
                success.Value,
                resolvedAccount.UserId
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to manage sharing for this book."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await conflictMapper.MapAsync(
                bookKey,
                bookId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected rotate book share link result."),
        };
    }
}
