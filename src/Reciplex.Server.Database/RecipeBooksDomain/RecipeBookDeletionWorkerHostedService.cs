using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Reciplex.Server.Database.RecipeBooksDomain;

/// <summary>
/// Hosted service that finishes deletion of recipe books
/// </summary>
/// <param name="logger">logger for this instance</param>
/// <param name="booksService">service for manipulating database objects</param>
/// <param name="recipesService">service for getting recipe data</param>
/// <param name="searchExportStatusRepository">service with search export status</param>
/// <param name="metrics">metrics for the deletion workers</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class RecipeBookDeletionWorkerHostedService(
    ILogger<RecipeBookDeletionWorkerHostedService> logger,
    IRecipeBooksService booksService,
    IRecipesService recipesService,
    IRecipeSearchExportStatusRepository searchExportStatusRepository,
    DeletionMetrics metrics,
    TimeProvider timeProvider
) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.Info_RecipeBookLoopStarting();
        JitteredInterval interval = new(
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(10),
            timeProvider
        );
        try
        {
            await booksService.WaitForDeleteSignal(interval.GetDelay(), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunLoopOnceAsync(interval, stoppingToken);
        }
        logger.Info_RecipeBookLoopStopping();
    }

    /// <summary>
    /// Runs the loop once
    /// </summary>
    /// <param name="interval">jittered delay between polls</param>
    /// <param name="ct">async cancellation token</param>
    private async Task RunLoopOnceAsync(JitteredInterval interval, CancellationToken ct)
    {
        try
        {
            SearchTrackerCleanupResult cleanup =
                await searchExportStatusRepository.CleanupTrackersAsync(20, ct);
            metrics.SearchDeletionsAbandoned(cleanup.AbandonedCount);
            if (cleanup.ConfirmedCount + cleanup.AbandonedCount > 0)
            {
                await booksService.ClearBookDeletionBackoffAsync(ct);
                booksService.SignalDeletion();
            }

            // get next book off the delete queue
            DatabaseResultVariant<
                EmptySuccessResult,
                SuccessResult<RecipeBookDeletionQueueEntry>
            > queueEntry = await booksService.GetNextBookQueuedForDeletionAsync(ct);

            if (queueEntry.Result is SuccessResult<RecipeBookDeletionQueueEntry> successResult)
            {
                await TryDeleteBookAsync(successResult.Value, ct);
            }
            else
            {
                await booksService.WaitForDeleteSignal(interval.GetDelay(), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            metrics.TaskError(DeletionMetrics.TaskBookDeletion);
            // delay to prevent a tight loop on repeated failure
            logger.Error_BackgroundLoopFailure(ex);
            await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), ct);
        }
    }

    /// <summary>
    /// Attempts final purge of recipe book
    /// </summary>
    /// <param name="queueEntry">the book</param>
    /// <param name="ct">async cancellation token</param>
    private async Task TryDeleteBookAsync(
        RecipeBookDeletionQueueEntry queueEntry,
        CancellationToken ct
    )
    {
        try
        {
            await recipesService.QueueAllRecipesInBookForDeletionAsync(queueEntry.Id, ct);
            await searchExportStatusRepository.SetBookAndRecipesAsPendingDeleteAsync(
                queueEntry.Id,
                ct
            );

            await recipesService.PurgeAllPurgeableTrashedRecipesInBookAsync(queueEntry.Id, ct);

            if (await recipesService.AnyRecipesInBookAsync(queueEntry.Id, ct))
            {
                await booksService.RequeueRecipesBooksForDeletionAsync(
                    queueEntry.Id,
                    queueEntry.ConcurrencyTag,
                    ct
                );
                return;
            }

            DatabaseResultVariant<EmptySuccessResult, ConflictResult> result =
                await booksService.PurgeRecipeBookAsync(
                    queueEntry.Id,
                    queueEntry.ConcurrencyTag,
                    ct
                );

            if (result.Result is ConflictResult)
            {
                await booksService.RequeueRecipesBooksForDeletionAsync(
                    queueEntry.Id,
                    queueEntry.ConcurrencyTag,
                    ct
                );
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            metrics.TaskError(DeletionMetrics.TaskBookDeletion);
            logger.Error_BookDeleteFailed(queueEntry.Id, ex);
            await booksService.RequeueRecipesBooksForDeletionAsync(
                queueEntry.Id,
                queueEntry.ConcurrencyTag,
                ct
            );
        }
    }
}
