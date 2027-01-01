using Reciplex.Server.Database.Results;

namespace Reciplex.Server.Database.RecipesDomain;

/// <summary>
/// Provides services for interacting with recipes
/// </summary>
public interface IRecipesService
{
    /// <summary>
    /// Gets a recipe by Id
    /// </summary>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>the recipe if found. null if not found or if the user does not have access</returns>
    public Task<DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult>> GetRecipeAsync(
        long recipeId,
        long userId,
        CancellationToken cancellationToken
    );

    public Task<
        DatabaseResultVariant<SuccessResult<RecipeListEntryDao>, NotFoundResult>
    > GetRecipeListEntryAsync(long recipeId, long userId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a recipe to the trash
    /// </summary>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="concurrencyTag">recipe concurrency tag to ensure the remote is deleting the recipe they observed</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>task that resolves to the outcome of the async operation</returns>
    public Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > QueueRecipeDeleteAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Restores an individually trashed recipe from the trash
    /// </summary>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="concurrencyTag">recipe concurrency tag to ensure the remote is restoring the recipe they observed</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>task that resolves to the outcome of the async operation</returns>
    public Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > RestoreRecipeAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Permanently deletes a trashed recipe by scheduling it for immediate purging
    /// </summary>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="concurrencyTag">recipe concurrency tag to ensure the remote is deleting the recipe they observed</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>task that resolves to the outcome of the async operation</returns>
    public Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > PermanentlyDeleteRecipeAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Updates a recipe
    /// </summary>
    /// <param name="recipeId">the recipe id</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="concurrencyTag">recipe concurrency tag to ensure the remote is deleting the recipe they observed</param>
    /// <param name="args">Additional recipe data</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>task that resolves to the outcome of the async operation</returns>
    public Task<
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        >
    > UpdateRecipeAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        UpdateRecipeArgs args,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Creates a recipe
    /// </summary>
    /// <param name="bookId">the recipe book that the recipe will get added to</param>
    /// <param name="userId">id of the requesting user for access control</param>
    /// <param name="args">Additional recipe data</param>
    /// <param name="cancellationToken">cancels the async action</param>
    /// <returns>task that resolves to the outcome of the async operation</returns>
    public Task<
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult
        >
    > CreateRecipeAsync(
        long bookId,
        long userId,
        CreateRecipeArgs args,
        CancellationToken cancellationToken
    );
    Task<
        DatabaseResultVariant<SuccessResult<List<RecipeListEntryDao>>, NotFoundResult>
    > ListRecipesAsync(
        long userId,
        ListRecipesArgs args,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Lists individually trashed recipes in active books the user can edit
    /// </summary>
    /// <param name="userId">the id of the user</param>
    /// <param name="args">paging arguments</param>
    /// <param name="ct">cancels the async operation</param>
    /// <returns>the paged trashed recipes</returns>
    Task<
        DatabaseResultVariant<SuccessResult<List<TrashedRecipeDao>>, ValidationFailureResult>
    > ListTrashedRecipesAsync(long userId, ListRecipesArgs args, CancellationToken ct);

    /// <summary>
    /// Lists recipes inside a trashed book owned by <paramref name="userId"/>
    /// </summary>
    /// <param name="userId">the id of the owner</param>
    /// <param name="bookId">the id of the trashed book</param>
    /// <param name="args">paging arguments</param>
    /// <param name="ct">cancels the async operation</param>
    /// <returns>the paged recipes in the trashed book</returns>
    Task<
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            NotFoundResult,
            ValidationFailureResult
        >
    > ListRecipesInTrashedBookAsync(
        long userId,
        long bookId,
        ListRecipesArgs args,
        CancellationToken ct
    );

    /// <summary>
    /// Gets the full details of a trashed recipe visible to <paramref name="userId"/>
    /// </summary>
    /// <param name="userId">the id of the requesting user</param>
    /// <param name="recipeId">the id of the trashed recipe</param>
    /// <param name="ct">cancels the async operation</param>
    /// <returns>the trashed recipe details</returns>
    Task<
        DatabaseResultVariant<SuccessResult<TrashedRecipeDetailDao>, NotFoundResult>
    > GetTrashedRecipeAsync(long userId, long recipeId, CancellationToken ct);

    /// <summary>
    /// Marks every recipe in a trashed book as trashed without changing its individual trash
    /// state
    /// </summary>
    /// <param name="bookId">the id of the book</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of recipes updated</returns>
    Task<int> QueueAllRecipesInBookForDeletionAsync(long bookId, CancellationToken ct);

    /// <summary>
    /// Permanently removes trashed recipes that are due for purging and have no search tracker
    /// rows.
    /// </summary>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows dropped</returns>
    Task<int> PurgeAllDueTrashedRecipesAsync(CancellationToken ct);

    /// <summary>
    /// Permanently removes trashed recipes that are due for purging and have no search tracker
    /// rows.
    /// </summary>
    /// <param name="now">current unix timestamp in seconds</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows dropped</returns>
    Task<int> PurgeAllDueTrashedRecipesAsync(long now, CancellationToken ct);

    /// <summary>
    /// Permanently removes trashed recipes in a due trashed book that have no search tracker
    /// rows.
    /// </summary>
    /// <param name="bookId">the book to scope to</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows dropped</returns>
    Task<int> PurgeAllPurgeableTrashedRecipesInBookAsync(long bookId, CancellationToken ct);

    /// <summary>
    /// Checks if there are any recipes in the book
    /// </summary>
    /// <param name="bookId">the id of the book</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>result of the check</returns>
    Task<bool> AnyRecipesInBookAsync(long bookId, CancellationToken ct);
}
