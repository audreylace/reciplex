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
/// Gets a recipe book accessible to the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="bookMapper">maps books to MCP result shapes</param>
[McpServerToolType]
public sealed class GetBookTool(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpBookMapper bookMapper
)
{
    /// <summary>
    /// The tool name for getting a recipe book.
    /// </summary>
    public const string ToolName = "get_book";

    /// <summary>
    /// Gets a recipe book accessible to the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the book</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Get book",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description(
        "Get a recipe book by key, including its version, permissions, and sharing state."
    )]
    public async Task<Book> GetBookAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "bookKey", "account");
        if (stringIdProvider.AsLong(bookKey) is not long bookId || bookId < 0)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> result =
            await recipeBooksService.GetRecipeBookAsync(
                bookId,
                resolvedAccount.UserId,
                cancellationToken
            );

        return result.Result switch
        {
            SuccessResult<RecipeBookDao> success => bookMapper.Map(
                success.Value,
                resolvedAccount.UserId
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            _ => throw new InvalidOperationException("Unexpected get book result."),
        };
    }
}
