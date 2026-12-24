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
/// Deletes a recipe book accessible to the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="conflictMapper">maps stale book mutations to tool errors</param>
[McpServerToolType]
public sealed class DeleteBookTool(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    BookConflictMapper conflictMapper
)
{
    /// <summary>
    /// The tool name for deleting a recipe book.
    /// </summary>
    public const string ToolName = "delete_book";

    /// <summary>
    /// Deletes a recipe book and its recipes.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    [McpServerTool(
        Name = ToolName,
        Title = "Delete book",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description("Delete a recipe book and its recipes under the observed book version.")]
    public async Task DeleteBookAsync(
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
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > deleteResult = await recipeBooksService.QueueRecipeBookDeleteAsync(
            bookId,
            resolvedAccount.UserId,
            version,
            cancellationToken
        );

        switch (deleteResult.Result)
        {
            case EmptySuccessResult:
                return;
            case NotFoundResult:
                throw McpToolException.NotFound("Book was not found.");
            case ForbiddenResult:
                throw McpToolException.Forbidden("You do not have permission to delete this book.");
            case ConflictResult conflict:
                throw await conflictMapper.MapAsync(
                    bookKey,
                    bookId,
                    resolvedAccount.UserId,
                    conflict,
                    cancellationToken
                );
            default:
                throw new InvalidOperationException("Unexpected delete book result.");
        }
    }
}
