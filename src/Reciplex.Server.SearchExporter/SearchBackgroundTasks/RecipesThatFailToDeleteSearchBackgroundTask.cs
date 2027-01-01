using Microsoft.Extensions.Logging;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// Background service that marks search tracker rows with too many delete attempts as deleted
/// so poisoned rows cannot block permanent purges indefinitely.
/// </summary>
/// <param name="repository">repository managing recipe search rows</param>
/// <param name="logger">logger for the background task</param>
/// <param name="metrics">metrics for the search background tasks</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class RecipesThatFailToDeleteSearchBackgroundTask(
    IRecipeSearchExportStatusRepository repository,
    ILogger<RecipesThatFailToDeleteSearchBackgroundTask> logger,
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
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await interval.WaitAsync(stoppingToken);

                int markedDeleted = await repository.MarkRowsWithMaxDeleteAttemptsDeletedAsync(
                    MaxDeleteRetries,
                    stoppingToken
                );
                metrics.RowsPurged(
                    SearchExporterMetrics.PurgeReasonMaxDeleteAttempts,
                    markedDeleted
                );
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
