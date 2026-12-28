using System.ComponentModel;
using System.Security.Claims;
using FluentValidation;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for working with recipe books for the resolved account.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
/// <param name="publicUrlBuilder">builds public share URLs</param>
/// <param name="accountResolver">resolves the target account</param>
[McpServerToolType]
public sealed class BooksTools(
    IRecipeBooksService recipeBooksService,
    IStringIdProvider stringIdProvider,
    McpPublicUrlBuilder publicUrlBuilder,
    McpAccountResolver accountResolver
)
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The tool name for listing recipe books.
        /// </summary>
        public const string ListBooks = "list_books";

        /// <summary>
        /// The tool name for getting a recipe book.
        /// </summary>
        public const string GetBook = "get_book";

        /// <summary>
        /// The tool name for creating a recipe book.
        /// </summary>
        public const string CreateBook = "create_book";

        /// <summary>
        /// The tool name for updating a recipe book.
        /// </summary>
        public const string UpdateBook = "update_book";

        /// <summary>
        /// The tool name for deleting a recipe book.
        /// </summary>
        public const string DeleteBook = "delete_book";

        /// <summary>
        /// The tool name for rotating a recipe book share link.
        /// </summary>
        public const string RotateBookShareLink = "rotate_book_share_link";

        /// <summary>
        /// The tool name for disabling a recipe book share link.
        /// </summary>
        public const string DisableBookShareLink = "disable_book_share_link";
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
        Name = ToolNames.ListBooks,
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

            if (stringIdProvider.AsNonNegativeLong(cursor) is not long decodedBookId)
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
                bool hasBooksWriteScope = user.HasScope(Scopes.BooksWrite);
                List<Book> items =
                [
                    .. success
                        .Value.Take(effectiveLimit)
                        .Select(book => MapBook(book, resolvedAccount.UserId, hasBooksWriteScope)),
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
        Name = ToolNames.GetBook,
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

        McpAccountResolver.ResolvedAccount resolvedAccount = await accountResolver.ResolveAsync(
            user,
            account,
            cancellationToken
        );

        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> result =
            await recipeBooksService.GetRecipeBookAsync(
                bookId,
                resolvedAccount.UserId,
                cancellationToken
            );

        return result.Result switch
        {
            SuccessResult<RecipeBookDao> success => MapBook(
                success.Value,
                resolvedAccount.UserId,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            _ => throw new InvalidOperationException("Unexpected get book result."),
        };
    }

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
        Name = ToolNames.CreateBook,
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
            SuccessResult<RecipeBookDao> success => MapBook(
                success.Value,
                resolvedAccount.UserId,
                user.HasScope(Scopes.BooksWrite)
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            _ => throw new InvalidOperationException("Unexpected create book result."),
        };
    }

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
        Name = ToolNames.UpdateBook,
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

        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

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

        // bail early if the book has been updated
        if (current.ConcurrencyTag != version)
        {
            throw await MapConflictAsync(
                bookKey,
                bookId,
                resolvedAccount.UserId,
                new ConflictResult(current.ConcurrencyTag),
                cancellationToken
            );
        }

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
        McpArgumentValidator.ThrowFirstErrorIfInvalid(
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
            SuccessResult<RecipeBookDao> success => MapBook(
                success.Value,
                resolvedAccount.UserId,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to update this book."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await MapConflictAsync(
                bookKey,
                bookId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected update book result."),
        };
    }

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
        Name = ToolNames.DeleteBook,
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
        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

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
                throw await MapConflictAsync(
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
        Name = ToolNames.RotateBookShareLink,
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
        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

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
            SuccessResult<RecipeBookDao> success => MapBook(
                success.Value,
                resolvedAccount.UserId,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to manage sharing for this book."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await MapConflictAsync(
                bookKey,
                bookId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected rotate book share link result."),
        };
    }

    /// <summary>
    /// Disables a recipe book's share link under its observed version.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="user">the authenticated caller</param>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="version">the observed book version</param>
    /// <param name="account">the optional explicit account key</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the updated book</returns>
    [McpServerTool(
        Name = ToolNames.DisableBookShareLink,
        Title = "Disable book share link",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true
    )]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description(
        "Disable a recipe book's share link under its observed version; existing share links stop working."
    )]
    public async Task<Book> DisableBookShareLinkAsync(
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
        VersionValidator.ValidateOrThrow(version);
        long bookId = McpArgumentValidator.DecodeRequiredKey(
            stringIdProvider,
            bookKey,
            "bookKey",
            "Book key",
            "Book was not found."
        );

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
            BookShareKeyUpdateKind.Clear,
            cancellationToken
        );

        return updateResult.Result switch
        {
            SuccessResult<RecipeBookDao> success => MapBook(
                success.Value,
                resolvedAccount.UserId,
                user.HasScope(Scopes.BooksWrite)
            ),
            NotFoundResult => throw McpToolException.NotFound("Book was not found."),
            ForbiddenResult => throw McpToolException.Forbidden(
                "You do not have permission to manage sharing for this book."
            ),
            ValidationFailureResult failure => throw McpArgumentValidator.ToValidationException(
                failure
            ),
            ConflictResult conflict => throw await MapConflictAsync(
                bookKey,
                bookId,
                resolvedAccount.UserId,
                conflict,
                cancellationToken
            ),
            _ => throw new InvalidOperationException("Unexpected disable book share link result."),
        };
    }

    /// <summary>
    /// Maps a stale book mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="bookId">the book id</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    private Task<McpToolException> MapConflictAsync(
        string bookKey,
        long bookId,
        long accountUserId,
        ConflictResult conflict,
        CancellationToken cancellationToken
    ) =>
        McpConflictMapper.MapAsync(
            "book",
            bookKey,
            "Book was not found.",
            conflict,
            async ct =>
            {
                DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> current =
                    await recipeBooksService.GetRecipeBookAsync(bookId, accountUserId, ct);
                return current.Result switch
                {
                    SuccessResult<RecipeBookDao> success => success.Value.ConcurrencyTag,
                    NotFoundResult => null,
                    _ => throw new InvalidOperationException("Unexpected get book result."),
                };
            },
            cancellationToken
        );

    /// <summary>
    /// Maps a recipe book for the resolved account.
    /// </summary>
    /// <param name="book">the book domain object</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <param name="hasBooksWriteScope">whether the caller has the books write scope</param>
    /// <returns>the MCP book result</returns>
    private Book MapBook(RecipeBookDao book, long accountUserId, bool hasBooksWriteScope)
    {
        string bookKey = stringIdProvider.AsString(book.Id);
        bool sharingEnabled = !string.IsNullOrWhiteSpace(book.ShareKey);
        return new Book
        {
            BookKey = bookKey,
            Name = book.Name,
            ShortDescription = book.ShortDescription,
            Owned = book.OwningUserId == accountUserId,
            MayEdit = book.MayEditBook && hasBooksWriteScope,
            Sharing = new BookSharing
            {
                Enabled = sharingEnabled,
                ShareUrl =
                    sharingEnabled && book.MayShareBook
                        ? publicUrlBuilder.BuildBookInvitationUrl(bookKey, book.ShareKey)
                        : null,
            },
            Version = book.ConcurrencyTag,
        };
    }
}
