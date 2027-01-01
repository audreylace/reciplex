using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NodaTime;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database.SearchIndexTrackingDomain;

/// <summary>
/// Implements <see cref="IRecipeSearchExportStatusRepository"/>
/// </summary>
/// <param name="dbFactory">db connection factory</param>
/// <param name="clock">clock for getting utc time</param>
sealed class RecipeSearchExportStatusRepository(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IClock clock
) : IRecipeSearchExportStatusRepository
{
    /// <summary>
    /// Bounded channel used like a conditional variable. Signals search extraction when there is work.
    /// </summary>
    private readonly Channel<long> _hasExtractionWorkChannel = Channel.CreateBounded<long>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropWrite,
        }
    );

    /// <summary>
    /// Bounded channel used like a conditional variable. Signals search extraction when there is work.
    /// </summary>
    private readonly Channel<long> _hasDeletionWorkChannel = Channel.CreateBounded<long>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropWrite,
        }
    );

    /// <inheritdoc />
    public async Task<int> BreakLeasesAsync(
        TimeSpan leaseMaxLookBack,
        TimeSpan leaseMaxLookAhead,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        long before = (long)(now - leaseMaxLookBack.TotalSeconds);
        long after = (long)(now + leaseMaxLookAhead.TotalSeconds);

        return await db
            .SearchExtractionTrackers.Where(e =>
                (
                    e.LeaseExpireTime != null
                    && (e.LeaseExpireTime < before || e.LeaseExpireTime > after)
                )
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<int> ClearLeasesAsync(
        List<long> rowIds,
        string leaseToken,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        return await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id) && e.LeaseToken == leaseToken && e.LeaseExpireTime != null
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<int> ReleaseLeasesForPendingDeleteAsync(
        List<long> rowIds,
        string leaseToken,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        return await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id)
                && e.LeaseToken == leaseToken
                && e.LeaseExpireTime != null
                && e.ExtractionStatus == SearchExtractionStatus.PendingDelete
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<int> RenewLeasesAsync(
        List<long> rowIds,
        string leaseToken,
        TimeSpan leaseExpireTime,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        long expireTime = (long)(now + leaseExpireTime.TotalSeconds);
        return await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id) && e.LeaseToken == leaseToken && e.LeaseExpireTime != null
            )
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.LeaseExpireTime, expireTime), ct);
    }

    /// <inheritdoc />
    public async Task<int> ClaimLeasesAsync(
        List<long> rowIds,
        string leaseToken,
        TimeSpan leaseExpireTime,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        long expireTime = (long)(now + leaseExpireTime.TotalSeconds);
        return await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id) && e.LeaseExpireTime == null && e.LeaseToken == null
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, expireTime)
                        .SetProperty(e => e.LeaseToken, leaseToken),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<List<long>> GetClaimedRowsIdsAsync(string leaseToken, CancellationToken ct)
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        return await db
            .SearchExtractionTrackers.Where(e =>
                e.LeaseToken == leaseToken && e.LeaseExpireTime != null
            )
            .Select(e => e.Id)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<List<IExtractedSearchRow>> ExtractRecordsAsync(
        List<long> rowIds,
        string leaseToken,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        return await db
            .SearchExtractionTrackers.AsNoTracking()
            .Where(searchExtractState =>
                rowIds.Contains(searchExtractState.Id)
                && searchExtractState.ExtractionStatus == SearchExtractionStatus.PendingExtraction
                && searchExtractState.LeaseToken == leaseToken
                && searchExtractState.LeaseExpireTime != null
            )
            .Select(row =>
                (IExtractedSearchRow)(
                    row.RowKind == SearchExportRowKind.Book
                        ? new BookRecordDataExtractedFromDatabase(
                            row.Id,
                            row.Book!.Name,
                            row.Book!.ShortDescription,
                            row.RecipeBookFk
                        )
                    : row.RowKind == SearchExportRowKind.Recipe && row.RecipeFk != null
                        ? new RecipeRecordDataExtractedFromDatabase(
                            row.Id,
                            (long)row.RecipeFk!,
                            row.Recipe!.Name,
                            row.Recipe!.ShortDescription,
                            row.RecipeBookFk
                        )
                    : new InvalidRowExtractedFromDatabase(row.Id)
                )
            )
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<List<long>> GetPendingRecordsAsync(
        int limit,
        int maxRetries,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        return await db
            .SearchExtractionTrackers.AsNoTracking()
            .Where(searchExtractState =>
                // look for records never extracted or have since changed
                searchExtractState.ExtractionStatus == SearchExtractionStatus.PendingExtraction
                && searchExtractState.LeaseExpireTime == null
                && (
                    // filter out records that are broken and respect retry backoff
                    (
                        searchExtractState.NextRetryTime == null
                        || searchExtractState.NextRetryTime < now
                    )
                    && searchExtractState.RetryCount < maxRetries
                )
            )
            .OrderBy(row => row.NextRetryTime)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .Take(limit)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<int> RecordExtractionSuccessAsync(
        long id,
        string leaseToken,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        return await db
            .SearchExtractionTrackers.Where(searchExtractState =>
                searchExtractState.Id == id
                && searchExtractState.LeaseToken == leaseToken
                && searchExtractState.LeaseExpireTime != null
                && searchExtractState.ExtractionStatus == SearchExtractionStatus.PendingExtraction
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null)
                        .SetProperty(e => e.RetryCount, 0)
                        .SetProperty(e => e.NextRetryTime, (long?)null)
                        .SetProperty(
                            e => e.ExtractionStatus,
                            e => SearchExtractionStatus.Extracted
                        ),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<int> RecordExtractionFailureAsync(
        long rowId,
        string leaseToken,
        int maxRetries,
        CancellationToken ct
    )
    {
        return await UpdateRetryCountersAsync(
            rowId,
            maxRetries,
            leaseToken,
            SearchExtractionStatus.PendingExtraction,
            ct
        );
    }

    /// <inheritdoc />
    public async Task<List<long>> GetRowsToDeleteAsync(
        int limit,
        int maxRetries,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        return await db
            .SearchExtractionTrackers.Where(e =>
                e.LeaseExpireTime == null
                && e.LeaseToken == null
                && e.ExtractionStatus == SearchExtractionStatus.PendingDelete
                && (e.NextRetryTime == null || e.NextRetryTime < now)
                && e.RetryCount < maxRetries
            )
            .OrderBy(row => row.NextRetryTime)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .Take(limit)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<int> FinishRowsDeletionAsync(
        List<long> rowIds,
        string leaseToken,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        int released = await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id)
                && e.LeaseToken == leaseToken
                && e.LeaseExpireTime != null
                && e.ExtractionStatus != SearchExtractionStatus.PendingDelete
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );

        int markedDeleted = await db
            .SearchExtractionTrackers.Where(e =>
                rowIds.Contains(e.Id)
                && e.LeaseToken == leaseToken
                && e.LeaseExpireTime != null
                && e.ExtractionStatus == SearchExtractionStatus.PendingDelete
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null)
                        .SetProperty(e => e.RetryCount, 0)
                        .SetProperty(e => e.NextRetryTime, (long?)null)
                        .SetProperty(e => e.ExtractionStatus, SearchExtractionStatus.Deleted),
                ct
            );

        await transaction.CommitAsync(ct);

        if (released > 0)
        {
            SignalExtractionWork();
        }

        return markedDeleted;
    }

    /// <inheritdoc />
    public async Task<int> RecordRowDeletionFailedAsync(
        long rowId,
        long maxRetries,
        string leaseToken,
        CancellationToken ct
    )
    {
        return await UpdateRetryCountersAsync(
            rowId,
            maxRetries,
            leaseToken,
            SearchExtractionStatus.PendingDelete,
            ct
        );
    }

    private async Task<int> UpdateRetryCountersAsync(
        long rowId,
        long maxRetries,
        string leaseToken,
        SearchExtractionStatus searchExtractionStatus,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext db = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();

        var row = await db
            .SearchExtractionTrackers.Where(searchExtractState =>
                searchExtractState.Id == rowId
                && searchExtractState.ExtractionStatus == searchExtractionStatus
                && searchExtractState.LeaseToken == leaseToken
                && searchExtractState.LeaseExpireTime != null
            )
            .Select(row => new { row.RetryCount })
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            int released = await db
                .SearchExtractionTrackers.Where(e =>
                    e.Id == rowId
                    && e.LeaseToken == leaseToken
                    && e.LeaseExpireTime != null
                    && e.ExtractionStatus != searchExtractionStatus
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                            .SetProperty(e => e.LeaseToken, (string?)null),
                    ct
                );
            if (released > 0)
            {
                SignalExtractionWork();
            }

            return 0;
        }

        int newRetry = (int)Math.Min(maxRetries, row.RetryCount + 1);
        long backoffSeconds = 1L << row.RetryCount;
        long nextRetryTime = now + backoffSeconds;

        return await db
            .SearchExtractionTrackers.Where(searchExtractState =>
                searchExtractState.Id == rowId
                && searchExtractState.ExtractionStatus == searchExtractionStatus
                && searchExtractState.LeaseToken == leaseToken
                && searchExtractState.LeaseExpireTime != null
                && searchExtractState.RetryCount == row.RetryCount
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null)
                        .SetProperty(e => e.RetryCount, e => newRetry)
                        .SetProperty(e => e.NextRetryTime, e => nextRetryTime),
                ct
            );
    }

    /// <inheritdoc />
    public async Task<bool> SetBookAndRecipesAsPendingDeleteAsync(long bookId, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);

        int rowCount = await dbContext
            .SearchExtractionTrackers.Where(r => r.RecipeBookFk == bookId)
            .QueuePendingDeleteAsync(ct);

        if (rowCount > 0)
        {
            SignalDeletionWork();
        }

        return rowCount > 0;
    }

    /// <inheritdoc />
    public async Task<int> AbandonExpiredPendingDeletesAsync(CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        long now = clock.NowUtcUnixSeconds();
        return await WhereEntityDeadlinePassed(
                dbContext.SearchExtractionTrackers.Where(row =>
                    row.ExtractionStatus == SearchExtractionStatus.PendingDelete
                    && row.LeaseExpireTime == null
                    && row.LeaseToken == null
                ),
                dbContext,
                now
            )
            .ExecuteDeleteAsync(ct);
    }

    /// <inheritdoc />
    public async Task<SearchTrackerCleanupResult> CleanupTrackersAsync(
        int maxDeleteAttempts,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(
            ct
        );
        long now = clock.NowUtcUnixSeconds();

        int confirmedCount = await WhereEntityDeadlinePassed(
                dbContext.SearchExtractionTrackers.Where(row =>
                    row.ExtractionStatus == SearchExtractionStatus.Deleted
                ),
                dbContext,
                now
            )
            .ExecuteDeleteAsync(ct);

        int abandonedCount = await WhereEntityDeadlinePassed(
                dbContext.SearchExtractionTrackers.Where(row =>
                    row.ExtractionStatus == SearchExtractionStatus.PendingDelete
                    && row.RetryCount >= maxDeleteAttempts
                    && row.LeaseExpireTime == null
                    && row.LeaseToken == null
                ),
                dbContext,
                now
            )
            .ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);
        return new SearchTrackerCleanupResult(confirmedCount, abandonedCount);
    }

    /// <summary>
    /// Filters tracker rows whose owning recipe or book has reached its permanent-deletion
    /// deadline at or before <paramref name="cutoff"/>.
    /// </summary>
    /// <param name="query">tracker rows to filter</param>
    /// <param name="dbContext">database context used for correlated checks</param>
    /// <param name="cutoff">latest deadline that has passed</param>
    /// <returns>filtered tracker rows</returns>
    private static IQueryable<SearchExtractionStatusDbObject> WhereEntityDeadlinePassed(
        IQueryable<SearchExtractionStatusDbObject> query,
        ApplicationDbContext dbContext,
        long cutoff
    )
    {
        return query.Where(row =>
            (
                row.RowKind == SearchExportRowKind.Book
                && dbContext.RecipeBooks.Any(book =>
                    book.Id == row.RecipeBookFk
                    && book.TrashedTime != null
                    && (book.PurgeAfter ?? book.TrashedTime) <= cutoff
                )
            )
            || (
                row.RowKind == SearchExportRowKind.Recipe
                && dbContext.Recipes.Any(recipe =>
                    recipe.Id == row.RecipeFk
                    && recipe.IsTrashed
                    && (
                        (recipe.UserPurgeAfter != null && recipe.UserPurgeAfter <= cutoff)
                        || (
                            recipe.BookTrashedTime != null
                            && dbContext.RecipeBooks.Any(book =>
                                book.Id == recipe.RecipeBookFk
                                && book.TrashedTime != null
                                && (book.PurgeAfter ?? book.TrashedTime) <= cutoff
                            )
                        )
                    )
                )
            )
        );
    }

    /// <inheritdoc />
    public async Task<SearchExportResetResult> ResetAllTrackingStatusesAsync(CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(
            ct
        );

        int pendingDeletes = await dbContext
            .SearchExtractionTrackers.Where(row =>
                row.ExtractionStatus == SearchExtractionStatus.PendingDelete
                || row.ExtractionStatus == SearchExtractionStatus.Deleted
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.RetryCount, 0)
                        .SetProperty(e => e.NextRetryTime, (long?)null)
                        .SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );

        int pendingExtractions = await dbContext
            .SearchExtractionTrackers.Where(row =>
                row.ExtractionStatus != SearchExtractionStatus.PendingDelete
                && row.ExtractionStatus != SearchExtractionStatus.Deleted
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.ExtractionStatus, SearchExtractionStatus.PendingExtraction)
                        .SetProperty(e => e.RetryCount, 0)
                        .SetProperty(e => e.NextRetryTime, (long?)null)
                        .SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );

        await transaction.CommitAsync(ct);

        return new SearchExportResetResult(pendingExtractions, pendingDeletes);
    }

    /// <inheritdoc />
    public void SignalExtractionWork()
    {
        _hasExtractionWorkChannel.Writer.TryWrite(0);
    }

    /// <inheritdoc />
    public Task WaitForExtractionWorkAsync(TimeSpan timeout, CancellationToken ct)
    {
        return _hasExtractionWorkChannel.WaitOnChannel(timeout, ct);
    }

    /// <inheritdoc />
    public void SignalDeletionWork()
    {
        _hasDeletionWorkChannel.Writer.TryWrite(0);
    }

    /// <inheritdoc />
    public Task WaitForDeletionWorkAsync(TimeSpan timeout, CancellationToken ct)
    {
        return _hasDeletionWorkChannel.WaitOnChannel(timeout, ct);
    }
}
