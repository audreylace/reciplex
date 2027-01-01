using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Options;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter.HostedServices;

/// <summary>
/// Drops expired pending-delete tracker rows while search is disabled so their entities can be
/// purged without waiting for deletion attempts that cannot run.
/// </summary>
/// <param name="options">application options for search</param>
/// <param name="recipeSearchExportStatusRepository">search status repository</param>
/// <param name="logger">application logger</param>
/// <param name="metrics">metrics for the search background tasks</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class PurgeMarkedForDeletionHostedService(
    IOptions<SearchExporterOptions> options,
    IRecipeSearchExportStatusRepository recipeSearchExportStatusRepository,
    ILogger<PurgeMarkedForDeletionHostedService> logger,
    SearchExporterMetrics metrics,
    TimeProvider timeProvider
) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Enable)
        {
            return;
        }

        JitteredInterval interval = new(
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(1),
            timeProvider
        );
        try
        {
            await recipeSearchExportStatusRepository.WaitForDeletionWorkAsync(
                interval.GetDelay(),
                stoppingToken
            );
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await recipeSearchExportStatusRepository.AbandonExpiredPendingDeletesAsync(
                    stoppingToken
                );
                await recipeSearchExportStatusRepository.WaitForDeletionWorkAsync(
                    interval.GetDelay(),
                    stoppingToken
                );
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskPurgeMarkedForDeletion);
                logger.LogError(ex, "Dropping expired search deletion rows failed");
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
