namespace Reciplex.Server.Database.SearchIndexTrackingDomain;

/// <summary>
/// Counts of search tracker rows removed after their entities became ineligible for restore
/// </summary>
/// <param name="ConfirmedCount">Number of confirmed deletions that were removed.</param>
/// <param name="AbandonedCount">Number of unconfirmed deletions that were abandoned.</param>
public sealed record class SearchTrackerCleanupResult(int ConfirmedCount, int AbandonedCount);
