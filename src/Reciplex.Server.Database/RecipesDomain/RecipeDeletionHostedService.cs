using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Reciplex.Server.Database.RecipesDomain;

/// <summary>
/// Background service that does final recipe purging from the database
/// </summary>
/// <param name="recipesService">repository holding recipes</param>
/// <param name="recipeSearchExportStatusRepository">repository for recipe search extraction status</param>
/// <param name="logger">logger for this instance</param>
/// <param name="metrics">metrics for the deletion workers</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class RecipeDeletionHostedService(
    IRecipesService recipesService,
    IRecipeBooksService booksService,
    IRecipeSearchExportStatusRepository recipeSearchExportStatusRepository,
    ILogger<RecipeDeletionHostedService> logger,
    DeletionMetrics metrics,
    TimeProvider timeProvider
) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.Info_StartingRecipePurgeWorker();
        JitteredInterval interval = new(
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(10),
            timeProvider
        );
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await interval.WaitAsync(stoppingToken);

                SearchTrackerCleanupResult cleanup =
                    await recipeSearchExportStatusRepository.CleanupTrackersAsync(
                        20,
                        stoppingToken
                    );
                metrics.SearchDeletionsAbandoned(cleanup.AbandonedCount);
                if (cleanup.ConfirmedCount + cleanup.AbandonedCount > 0)
                {
                    await booksService.ClearBookDeletionBackoffAsync(stoppingToken);
                    booksService.SignalDeletion();
                }

                await recipesService.PurgeAllDueTrashedRecipesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // application stopping
            }
            catch (Exception ex)
            {
                metrics.TaskError(DeletionMetrics.TaskRecipeDeletion);
                logger.Error_RecipeDeletionLoopFailed(ex);
                // delay to prevent a tight loop on repeated failure
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        logger.Info_StoppingRecipePurgeWorker();
    }
}
