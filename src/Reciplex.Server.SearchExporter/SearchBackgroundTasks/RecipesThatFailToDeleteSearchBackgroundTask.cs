using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// Background service that purges recipes with too many
/// delete attempts.
/// </summary>
/// <param name="repository">repository managing recipe search rows</param>
/// <param name="logger">logger for the hosted service</param>
/// <param name="metrics">metrics for the search background tasks</param>
sealed class RecipesThatFailToDeleteSearchBackgroundTask(
    IRecipeSearchExportStatusRepository repository,
    ILogger<RecipesThatFailToDeleteSearchBackgroundTask> logger,
    SearchExporterMetrics metrics
) : ISearchBackgroundTask
{
    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer periodicTimer = new(TimeSpan.FromMinutes(10));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int purged = await repository.PurgeRowsWithMaxDeleteAttemptsAsync(
                    20,
                    stoppingToken
                );
                metrics.RowsPurged(SearchExporterMetrics.PurgeReasonMaxDeleteAttempts, purged);
                await periodicTimer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // exit on shutdown
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskMaxRetryPurge);
                logger.Error_PurgingRecipesFailed(ex);
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
