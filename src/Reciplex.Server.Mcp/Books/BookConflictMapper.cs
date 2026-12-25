using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Books;

/// <summary>
/// Maps stale book mutations to version-conflict tool errors.
/// </summary>
/// <param name="recipeBooksService">the recipe books domain service</param>
public sealed class BookConflictMapper(IRecipeBooksService recipeBooksService)
{
    /// <summary>
    /// Maps a stale book mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="bookKey">the opaque book key</param>
    /// <param name="bookId">the book id</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    public Task<McpToolException> MapAsync(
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
}
