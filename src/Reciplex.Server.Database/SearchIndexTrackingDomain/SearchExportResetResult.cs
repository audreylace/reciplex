namespace Reciplex.Server.Database.SearchIndexTrackingDomain;

/// <summary>
/// Counts of search export rows affected by a
/// <see cref="IRecipeSearchExportStatusRepository.ResetAllTrackingStatusesAsync"/> call.
/// </summary>
/// <param name="PendingExtractionCount">Number of rows reset to pending extraction.</param>
/// <param name="PendingDeleteCount">Number of rows kept queued for deletion.</param>
public sealed record class SearchExportResetResult(
    int PendingExtractionCount,
    int PendingDeleteCount
);
