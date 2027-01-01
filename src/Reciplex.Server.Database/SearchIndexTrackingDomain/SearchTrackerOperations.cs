using Microsoft.EntityFrameworkCore;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database.SearchIndexTrackingDomain;

/// <summary>
/// Shared status transitions for search extraction tracker rows
/// </summary>
internal static class SearchTrackerOperations
{
    /// <summary>
    /// Transitions tracker rows to <see cref="SearchExtractionStatus.PendingDelete"/> while preserving
    /// any active lease.
    /// </summary>
    /// <param name="query">the tracker rows to transition</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows updated</returns>
    public static Task<int> QueuePendingDeleteAsync(
        this IQueryable<SearchExtractionStatusDbObject> query,
        CancellationToken ct
    )
    {
        return query
            .Where(row =>
                row.ExtractionStatus != SearchExtractionStatus.PendingDelete
                && row.ExtractionStatus != SearchExtractionStatus.Deleted
            )
            .ExecuteUpdateAsync(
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
    /// <param name="ct">async cancellation token</param>
    /// <returns>number of rows updated</returns>
    public static Task<int> RestorePendingExtractionAsync(
        this IQueryable<SearchExtractionStatusDbObject> query,
        CancellationToken ct
    )
    {
        return query.ExecuteUpdateAsync(
            s =>
                s.SetProperty(e => e.RetryCount, 0)
                    .SetProperty(e => e.ExtractionStatus, SearchExtractionStatus.PendingExtraction)
                    .SetProperty(e => e.NextRetryTime, (long?)null),
            ct
        );
    }
}
