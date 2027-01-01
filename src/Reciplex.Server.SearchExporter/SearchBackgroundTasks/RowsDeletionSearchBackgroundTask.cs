using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// Removes documents pending deletion from the search index periodically and marks their
/// tracker rows as deleted. Tracker rows are retained until the entity is permanently purged.
/// </summary>
/// <param name="exportStatusRepo">tracks status of data exportation to the search index</param>
/// <param name="searchIndexRepo">repository of search data</param>
/// <param name="options">search index application options</param>
/// <param name="concurrencyTagProvider">Used to generate lease tokens</param>
/// <param name="leaseRenewer">instance for renewing leases</param>
/// <param name="logger">instance logger</param>
/// <param name="metrics">metrics for the search background tasks</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class RowsDeletionSearchBackgroundTask(
    IRecipeSearchExportStatusRepository exportStatusRepo,
    ISearchIndexRepository searchIndexRepo,
    IOptions<SearchExporterOptions> options,
    IConcurrencyTagProvider concurrencyTagProvider,
    LeaseRenewer leaseRenewer,
    ILogger<RowsDeletionSearchBackgroundTask> logger,
    SearchExporterMetrics metrics,
    TimeProvider timeProvider
) : ISearchBackgroundTask
{
    /// <summary>
    /// Maximum number of failed delete attempts before a poisoned tracker row is marked deleted.
    /// </summary>
    private const int MaxDeleteRetries = 20;

    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        JitteredInterval interval = new(
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(1),
            timeProvider
        );
        try
        {
            await exportStatusRepo.WaitForDeletionWorkAsync(interval.GetDelay(), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // look for potential rows whose documents could be deleted from the search index
                List<long> entries = await exportStatusRepo.GetRowsToDeleteAsync(
                    options.Value.SearchDeleteBatchSize,
                    MaxDeleteRetries,
                    stoppingToken
                );

                // delay if no rows were found, otherwise delete them
                if (entries.Count < 1)
                {
                    await exportStatusRepo.WaitForDeletionWorkAsync(
                        interval.GetDelay(),
                        stoppingToken
                    );
                }
                else
                {
                    await DeleteRowsFromIndexAsync(entries, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // exit on shutdown
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskRowsDeletion);
                logger.Error_DeleteRowsFromIndexFailed(ex);

                // delay to prevent a tight loop on repeated failure
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    /// <summary>
    /// Attempts to claim some subset of <paramref name="candidates"/> and then delete them from the search index
    /// </summary>
    /// <param name="candidates">ids to claim and delete</param>
    /// <param name="ct">cancels the operation</param>
    private async Task DeleteRowsFromIndexAsync(List<long> candidates, CancellationToken ct)
    {
        // generate a unique lease token to identify our lease
        string leaseToken = concurrencyTagProvider.NextTag();

        int claimCount = await exportStatusRepo.ClaimLeasesAsync(
            candidates,
            leaseToken,
            TimeSpan.FromMinutes(5),
            ct
        );
        if (claimCount < 1)
        {
            return; // claimed nothing; exit
        }

        // determine the actual ids of claimed rows as its not guaranteed that we got all of candidates
        List<long> claimedIds = await exportStatusRepo.GetClaimedRowsIdsAsync(leaseToken, ct);
        if (claimedIds.Count < 1)
        {
            return;
        }

        using CancellationTokenSource cancellationTokenSource =
            CancellationTokenSource.CreateLinkedTokenSource(ct);

        // renew held rows in a background task
        Task renewerTask = RenewIdsPeriodicallyAsync(
            leaseToken,
            claimedIds,
            cancellationTokenSource
        );

        bool delay = false;

        // Ensure unlock on exception to minimize delays.
        // Otherwise rows will be locked up to 10 minutes
        // resulting in end user delays.
        List<long> rowsToUnlock = claimedIds;
        List<long> rowsToDelete = [];
        List<long> rowsThatFailed = [];
        try
        {
            IndexMutationOperationOutcome outcome = await searchIndexRepo.DeleteDocumentsAsync(
                claimedIds,
                cancellationTokenSource.Token
            );

            switch (outcome)
            {
                case IndexMutationOperationOutcome.Success:
                    rowsToUnlock = [];
                    rowsToDelete = claimedIds; // deletion completion clears leases and marks rows deleted
                    break;

                case IndexMutationOperationOutcome.Error:
                    delay = true; // pause to avoid tight loop during search index outage
                    break;

                case IndexMutationOperationOutcome.BatchFailed:
                    // Try one by one in case the failure was caused by one or several in the batch.
                    // The search index aborts the batch upload when one or more failed.
                    metrics.BatchPoisoned(SearchExporterMetrics.OperationDelete);
                    (rowsToDelete, rowsThatFailed, rowsToUnlock) =
                        await DeleteRowsFromIndexInSerialAsync(
                            claimedIds,
                            cancellationTokenSource.Token
                        );
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            metrics.TaskError(SearchExporterMetrics.TaskRowsDeletion);
            logger.Error_DeleteRowsFromIndexFailed(ex);
            delay = true;
        }

        metrics.RowsFailed(SearchExporterMetrics.OperationDelete, rowsThatFailed.Count);

        await CancelSourceAsync(cancellationTokenSource);

        try
        {
            await renewerTask;
        }
        catch (Exception ex)
        {
            logger.Error_RenewTaskFailed(ex);
        }

        if (ct.IsCancellationRequested) // release locks on shutdown or error
        {
            using CancellationTokenSource cancellation = new();
            cancellation.CancelAfter(TimeSpan.FromSeconds(5));
            await UpdateSearchRowsAsync(leaseToken, claimedIds, [], [], cancellation.Token);
        }
        else
        {
            // records outcomes to the database and clear leases
            await UpdateSearchRowsAsync(leaseToken, rowsToUnlock, rowsToDelete, rowsThatFailed, ct);
        }

        if (delay && !ct.IsCancellationRequested)
        {
            await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), ct);
        }
    }

    /// <summary>
    /// Cancels <paramref name="cancellationTokenSource"/> handling and errors
    /// </summary>
    /// <param name="cancellationTokenSource">token source to cancel</param>
    private async Task CancelSourceAsync(CancellationTokenSource cancellationTokenSource)
    {
        try
        {
            if (!cancellationTokenSource.IsCancellationRequested)
            {
                await cancellationTokenSource.CancelAsync();
            }
        }
        catch (Exception ex)
        {
            logger.Error_FailedToCancelTokenSource(ex);
        }
    }

    /// <summary>
    /// Renews leases on rows periodically until the token bound to <paramref name="cancellationTokenSource"/>
    /// is cancelled.
    /// </summary>
    /// <param name="leaseToken">token identifying our lease</param>
    /// <param name="claimedIds">the ids to renew</param>
    /// <param name="cancellationTokenSource">token cancellation source. Cancelled when the renewer task returns.</param>
    private async Task RenewIdsPeriodicallyAsync(
        string leaseToken,
        List<long> claimedIds,
        CancellationTokenSource cancellationTokenSource
    )
    {
        try
        {
            await leaseRenewer.ExecuteAsync(
                leaseToken,
                claimedIds,
                TimeSpan.FromMinutes(5), // lease is valid for 5 minutes
                TimeSpan.FromSeconds(30), // renew every 30 seconds
                8, // try renew up to 8 times on failure
                cancellationTokenSource.Token
            );
        }
        catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
        { }
        finally
        {
            await CancelSourceAsync(cancellationTokenSource);
        }
    }

    /// <summary>
    /// Releases leases and records export outcomes to database.
    /// <paramref name="rowsThatFailed"/>, <paramref name="rowsToDelete"/>, <paramref name="rowsToUnlock"/>
    /// should not have any overlapping ids.
    /// </summary>
    /// <param name="leaseToken">token identifying the lease</param>
    /// <param name="rowsToUnlock">rows whose lease should be cleared and no outcome recorded</param>
    /// <param name="rowsToDelete">rows whose documents were removed from the search index and whose tracker rows should be marked deleted</param>
    /// <param name="rowsThatFailed">rows whose document deletion failed</param>
    /// <param name="ct">cancels the async operation</param>
    private async Task UpdateSearchRowsAsync(
        string leaseToken,
        List<long> rowsToUnlock,
        List<long> rowsToDelete,
        List<long> rowsThatFailed,
        CancellationToken ct
    )
    {
        if (rowsToUnlock.Count > 0)
        {
            try
            {
                int cleared = await exportStatusRepo.ClearLeasesAsync(rowsToUnlock, leaseToken, ct);
                if (cleared > 0)
                {
                    // clearing a lease may have freed a row that was restored while this
                    // deletion was in flight; wake extraction so it is re-upserted promptly
                    exportStatusRepo.SignalExtractionWork();
                }
            }
            catch (Exception ex)
                when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.Error_FailedToClearLeases(ex);
            }
        }

        if (rowsToDelete.Count > 0)
        {
            try
            {
                await exportStatusRepo.FinishRowsDeletionAsync(rowsToDelete, leaseToken, ct);
            }
            catch (Exception ex)
                when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.Error_FailedToDeleteRows(ex);
            }
        }

        if (rowsThatFailed.Count > 0)
        {
            foreach (long failedRowId in rowsThatFailed)
            {
                try
                {
                    await exportStatusRepo.RecordRowDeletionFailedAsync(
                        failedRowId,
                        MaxDeleteRetries,
                        leaseToken,
                        ct
                    );
                }
                catch (Exception ex)
                    when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    logger.Error_FailedToIncrementRowsFailureCounter(failedRowId, ex);
                }
            }
        }
    }

    /// <summary>
    /// Deletes rows from the search index one by one recording the outcome of each
    /// </summary>
    /// <param name="rowIds">set of ids</param>
    /// <param name="ct">cancels the async operation</param>
    /// <returns>
    /// tuple: first is the rows whose documents were removed from the index, second is the set of rows whose document removal failed,
    /// third is the set of rows skipped because <paramref name="ct"/> was cancelled or
    /// because of a network error.
    /// </returns>
    private async Task<(
        List<long> RowsToDelete,
        List<long> RowsThatFailed,
        List<long> RowsToUnlock
    )> DeleteRowsFromIndexInSerialAsync(List<long> rowIds, CancellationToken ct)
    {
        List<long> rowsToDelete = [];
        List<long> rowsThatFailed = [];
        HashSet<long> rowsHandled = [.. rowIds];

        foreach (long rowId in rowIds)
        {
            if (ct.IsCancellationRequested)
            {
                return new(rowsToDelete, rowsThatFailed, [.. rowsHandled]);
            }

            try
            {
                IndexMutationOperationOutcome outcome = await searchIndexRepo.DeleteDocumentsAsync(
                    [rowId],
                    ct
                );

                switch (outcome)
                {
                    case IndexMutationOperationOutcome.BatchFailed:
                        rowsThatFailed.Add(rowId);
                        rowsHandled.Remove(rowId);
                        logger.Error_DeletingRowFromIndexFailed(rowId);
                        break;
                    case IndexMutationOperationOutcome.Success:
                        rowsToDelete.Add(rowId);
                        rowsHandled.Remove(rowId);
                        break;
                    default:
                        return new(rowsToDelete, rowsThatFailed, [.. rowsHandled]);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                rowsThatFailed.Add(rowId);
                rowsHandled.Remove(rowId);
                logger.Error_DeletingRowFromIndexFailed(rowId, ex);
                await SafeDelay.DelayAsync(TimeSpan.FromMilliseconds(100), ct);

                if (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        return new(rowsToDelete, rowsThatFailed, [.. rowsHandled]);
    }
}
