using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Books;

/// <summary>
/// Creates recipe books owned by the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="bookMapper">maps books to MCP result shapes</param>
[McpServerToolType]
public sealed class CreateBookTool(
    IRecipeBooksService recipeBooksService,
    McpAccountResolver accountResolver,
    McpBookMapper bookMapper
)
{
    /// <summary>
    /// The tool name for creating a recipe book.
    /// </summary>
    public const string ToolName = "create_book";

    /// <summary>
    /// Creates a recipe book owned by the resolved account.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="name">the book name</param>
    /// <param name="shortDescription">the book short description</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the created book</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Create book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description("Create a new recipe book owned by the resolved account.")]
    public async Task<Book> CreateBookAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Book name (1-128 characters).")] string name,
        [Description("Book short description (0-256 characters).")] string shortDescription,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "name", "shortDescription", "account");

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<RecipeBookDao>, ValidationFailureResult> result =
            await recipeBooksService.CreateRecipeBookAsync(
                resolvedAccount.UserId,
                new CreateRecipeBookArgs { Name = name, ShortDescription = shortDescription },
                cancellationToken
            );

        return result.Result switch
        {
            SuccessResult<RecipeBookDao> success => bookMapper.Map(
                success.Value,
                resolvedAccount.UserId
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected create book result."),
        };
    }
}
