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
    public async Task<McpToolException> MapAsync(
        string bookKey,
        long bookId,
        long accountUserId,
        ConflictResult conflict,
        CancellationToken cancellationToken
    )
    {
        if (conflict.CurrentConcurrencyTag is { } currentConcurrencyTag)
        {
            return McpToolException.VersionConflict("book", bookKey, currentConcurrencyTag);
        }

        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> current =
            await recipeBooksService.GetRecipeBookAsync(bookId, accountUserId, cancellationToken);
        return current.Result switch
        {
            SuccessResult<RecipeBookDao> success => McpToolException.VersionConflict(
                "book",
                bookKey,
                success.Value.ConcurrencyTag
            ),
            NotFoundResult => McpToolException.NotFound("Book was not found."),
            _ => throw new InvalidOperationException("Unexpected get book result."),
        };
    }
}
