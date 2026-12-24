using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Books;

/// <summary>
/// Lists recipe books accessible to the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys and cursors</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="bookMapper">maps books to MCP result shapes</param>
[McpServerToolType]
public sealed class ListBooksTool(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpBookMapper bookMapper
)
{
    /// <summary>
    /// The tool name for listing recipe books.
    /// </summary>
    public const string ToolName = "list_books";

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
    /// Lists recipe books accessible to the resolved account, oldest first.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="limit">page size from 1 to 100, default 25</param>
    /// <param name="cursor">continuation token from the last returned book key</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the book page</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "List books",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description(
        "List recipe books owned by the resolved account or with approved access, oldest first, with versions and permissions."
    )]
    public async Task<Page<Book>> ListBooksAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("Page size from 1 to 100; defaults to 25.")] int? limit = DefaultLimit,
        [Description("Continuation token returned by a previous page.")] string? cursor = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(context, "limit", "cursor", "account");

        int effectiveLimit = limit ?? DefaultLimit;
        if (effectiveLimit is < MinLimit or > MaxLimit)
        {
            throw McpToolException.Validation(
                $"Limit must be between {MinLimit} and {MaxLimit}.",
                "limit"
            );
        }

        long? afterBookId = null;
        if (cursor is not null)
        {
            if (string.IsNullOrWhiteSpace(cursor))
            {
                throw McpToolException.Validation("Cursor must not be empty.", "cursor");
            }

            if (stringIdProvider.AsLong(cursor) is not long decodedBookId || decodedBookId < 0)
            {
                throw McpToolException.Validation("Cursor is invalid.", "cursor");
            }

            afterBookId = decodedBookId;
        }

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        DatabaseResultVariant<SuccessResult<List<RecipeBookDao>>, ValidationFailureResult> result =
            await recipeBooksService.ListRecipeBooksAsync(
                resolvedAccount.UserId,
                new ListRecipeBooksArgs
                {
                    AfterBookKey = afterBookId,
                    ResultOrder = RecordOrdering.ByIdIncreasing,
                    ResultCount = effectiveLimit + 1,
                },
                cancellationToken
            );

        switch (result.Result)
        {
            case SuccessResult<List<RecipeBookDao>> success:
                bool hasMore = success.Value.Count > effectiveLimit;
                List<Book> items =
                [
                    .. success
                        .Value.Take(effectiveLimit)
                        .Select(book => bookMapper.Map(book, resolvedAccount.UserId)),
                ];
                return new Page<Book>
                {
                    Items = items,
                    NextCursor = hasMore ? items[^1].BookKey : null,
                };
            case ValidationFailureResult failure:
                throw McpArgumentValidator.ToValidationException(failure);
            default:
                throw new InvalidOperationException("Unexpected list books result.");
        }
    }
}
