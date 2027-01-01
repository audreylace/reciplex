using Microsoft.EntityFrameworkCore;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database.SearchIndexTrackingDomain;

/// <summary>
/// Shared status transitions for search extraction tracker rows
/// </summary>
internal static class SearchTrackerOperations
{
    /// <summary>
    /// Filters tracker rows to entities whose effective trash state is trashed
    /// </summary>
    /// <remarks>
    /// Book rows follow the book's trash state. Recipe rows are trashed when either their
    /// book is trashed or the recipe was individually trashed. The row kind check is explicit
    /// so book rows are not matched against a recipe id.
    /// </remarks>
    /// <param name="query">the tracker rows to filter</param>
    /// <param name="dbContext">database context used for the correlated checks</param>
    /// <returns>filtered tracker rows</returns>
    public static IQueryable<SearchExtractionStatusDbObject> WhereEffectivelyTrashed(
        this IQueryable<SearchExtractionStatusDbObject> query,
        ApplicationDbContext dbContext
    )
    {
        return query.Where(row =>
            dbContext.RecipeBooks.Any(book =>
                book.Id == row.RecipeBookFk && book.TrashedTime != null
            )
            || (
                row.RowKind == SearchExportRowKind.Recipe
                && dbContext.Recipes.Any(recipe => recipe.Id == row.RecipeFk && recipe.IsTrashed)
            )
        );
    }

    /// <summary>
    /// Filters tracker rows to entities whose effective trash state is active
    /// </summary>
    /// <remarks>
    /// A book row is active whenever its book is active, regardless of trashed recipes inside
    /// it. A recipe row is active only when its book is active and the recipe is not trashed.
    /// The row kind check is explicit so book rows are not treated as recipes and a trashed
    /// recipe in the book does not hide the book row.
    /// </remarks>
    /// <param name="query">the tracker rows to filter</param>
    /// <param name="dbContext">database context used for the correlated checks</param>
    /// <returns>filtered tracker rows</returns>
    public static IQueryable<SearchExtractionStatusDbObject> WhereEffectivelyActive(
        this IQueryable<SearchExtractionStatusDbObject> query,
        ApplicationDbContext dbContext
    )
    {
        return query.Where(row =>
            dbContext.RecipeBooks.Any(book =>
                book.Id == row.RecipeBookFk && book.TrashedTime == null
            )
            && (
                row.RowKind == SearchExportRowKind.Book
                || (
                    row.RowKind == SearchExportRowKind.Recipe
                    && !dbContext.Recipes.Any(recipe =>
                        recipe.Id == row.RecipeFk && recipe.IsTrashed
                    )
                )
            )
        );
    }

    /// <summary>
    /// Transitions tracker rows to <see cref="SearchExtractionStatus.PendingDelete"/> while preserving
    /// any active lease.
    /// </summary>
    /// <param name="query">the tracker rows to transition</param>
    /// <param name="includeDeleted">when true rows already marked <see cref="SearchExtractionStatus.Deleted"/> are queued again</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows updated</returns>
    public static Task<int> QueuePendingDeleteAsync(
        this IQueryable<SearchExtractionStatusDbObject> query,
        bool includeDeleted,
        CancellationToken ct
    )
    {
        IQueryable<SearchExtractionStatusDbObject> filtered = includeDeleted
            ? query.Where(row => row.ExtractionStatus != SearchExtractionStatus.PendingDelete)
            : query.Where(row =>
                row.ExtractionStatus != SearchExtractionStatus.PendingDelete
                && row.ExtractionStatus != SearchExtractionStatus.Deleted
            );

        return filtered.ExecuteUpdateAsync(
            s =>
                s.SetProperty(e => e.RetryCount, 0)
                    .SetProperty(e => e.ExtractionStatus, SearchExtractionStatus.PendingDelete)
                    .SetProperty(e => e.NextRetryTime, (long?)null),
            ct
        );
    }

    /// <summary>
    /// Transitions tracker rows back to <see cref="SearchExtractionStatus.PendingExtraction"/> while
    /// preserving any active lease so an in-flight operation can release it on completion.
    /// </summary>
    /// <param name="query">the tracker rows to transition</param>
    /// <param name="onlyDeletionStatuses">when true only rows marked for deletion or already deleted are changed</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows updated</returns>
    public static Task<int> RestorePendingExtractionAsync(
        this IQueryable<SearchExtractionStatusDbObject> query,
        bool onlyDeletionStatuses,
        CancellationToken ct
    )
    {
        IQueryable<SearchExtractionStatusDbObject> filtered = onlyDeletionStatuses
            ? query.Where(row =>
                row.ExtractionStatus == SearchExtractionStatus.PendingDelete
                || row.ExtractionStatus == SearchExtractionStatus.Deleted
            )
            : query;

        return filtered.ExecuteUpdateAsync(
            s =>
                s.SetProperty(e => e.RetryCount, 0)
                    .SetProperty(e => e.ExtractionStatus, SearchExtractionStatus.PendingExtraction)
                    .SetProperty(e => e.NextRetryTime, (long?)null),
            ct
        );
    }
}
