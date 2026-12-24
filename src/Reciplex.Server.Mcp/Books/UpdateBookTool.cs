using System.ComponentModel;
using System.Security.Claims;
using FluentValidation;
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
/// Updates a recipe book accessible to the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="accountResolver">resolves the target account</param>
/// <param name="bookMapper">maps books to MCP result shapes</param>
/// <param name="conflictMapper">maps stale book mutations to tool errors</param>
[McpServerToolType]
public sealed class UpdateBookTool(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpAccountResolver accountResolver,
    McpBookMapper bookMapper,
    BookConflictMapper conflictMapper
)
{
    /// <summary>
    /// The tool name for updating a recipe book.
    /// </summary>
    public const string ToolName = "update_book";

    /// <summary>
    /// Updates a recipe book under its observed version, preserving omitted fields.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="name">the new book name</param>
    /// <param name="shortDescription">the new book short description</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated book</returns>
    [McpServerTool(
        Name = ToolName,
        Title = "Update book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description(
        "Update a recipe book's name or short description under its observed version, preserving omitted fields."
    )]
    public async Task<Book> UpdateBookAsync(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        [Description("The opaque book key.")] string bookKey,
        [Description("Observed book version.")] string version,
        [Description("New book name (1-128 characters).")] string? name = null,
        [Description("New book short description (0-256 characters).")]
            string? shortDescription = null,
        [Description("Optional account key; inferred when the caller has one account.")]
            string? account = null,
        CancellationToken cancellationToken = default
    )
    {
        McpArgumentValidator.RejectUnknownArguments(
            context,
            "bookKey",
            "version",
            "name",
            "shortDescription",
            "account"
        );
        // Optional strings bind to null both when omitted and when supplied as null;
        // inspect raw arguments to treat omission as "preserve" and explicit null as invalid.
        bool hasName = context.Params?.Arguments?.ContainsKey("name") == true;
        bool hasShortDescription =
            context.Params?.Arguments?.ContainsKey("shortDescription") == true;
        if (!hasName && !hasShortDescription)
        {
            throw McpToolException.Validation(
                "At least one of name or shortDescription is required."
            );
        }

        if (hasName && name is null)
        {
            throw McpToolException.Validation("Name must not be null.", "name");
        }

        if (hasShortDescription && shortDescription is null)
        {
            throw McpToolException.Validation(
                "Short description must not be null.",
                "shortDescription"
            );
        }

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

        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> currentResult =
            await recipeBooksService.GetRecipeBookAsync(
                bookId,
                resolvedAccount.UserId,
                cancellationToken
            );
        RecipeBookDao current = currentResult.Result switch
        {
            SuccessResult<RecipeBookDao> success => success.Value,
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            _ => throw new InvalidOperationException("Unexpected get book result."),
        };
        // Omitted fields preserve current values, while supplied fields replace them.
        // Unlike the REST full-replace update, callers may send only the fields to change;
        // the full merged book is still replaced in the domain update below.
        string updatedName = hasName && name is not null ? name : current.Name;
        string updatedShortDescription =
            hasShortDescription && shortDescription is not null
                ? shortDescription
                : current.ShortDescription;
        UpdateRecipeBookArgs updateArgs = new()
        {
            Name = updatedName,
            ShortDescription = updatedShortDescription,
            ConcurrencyTag = version,
        };
        McpArgumentValidator.ThrowIfInvalid(
            await new UpdateRecipeBookArgsValidator().ValidateAsync(updateArgs, cancellationToken)
        );

        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > updateResult = await recipeBooksService.UpdateRecipeBookAsync(
            bookId,
            resolvedAccount.UserId,
            updateArgs,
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
                "You do not have permission to update this book."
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
            _ => throw new InvalidOperationException("Unexpected update book result."),
        };
    }
}
