using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Abstractions;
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
        Stopwatch stopwatch = new();
        stopwatch.Start();
        bool isFirst = true; // flag to ensure cross sync runs at startup

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await interval.WaitAsync(stoppingToken);

                if (stopwatch.Elapsed > TimeSpan.FromMinutes(10) || isFirst)
                {
                    stopwatch.Restart();
                    int rowsRepaired =
                        await recipeSearchExportStatusRepository.CrossSyncRecipesDeletionStatusAsync(
                            stoppingToken
                        );

                    metrics.CrossSyncRepaired(rowsRepaired);
                    isFirst = false;
                }

                await recipesService.PurgeAllDeletedUnreferencedRecipesAsync(stoppingToken);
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
