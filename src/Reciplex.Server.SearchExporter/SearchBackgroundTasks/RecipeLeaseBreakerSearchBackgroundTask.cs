using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// Runs a periodic loop breaking leases that have not been renewed in the required time window
/// </summary>
/// <param name="repo">repository holding database rows storing search export state</param>
/// <param name="logger">logger for the hosted service</param>
/// <param name="metrics">metrics for the search background tasks</param>
sealed class RecipeLeaseBreakerSearchBackgroundTask(
    IRecipeSearchExportStatusRepository repo,
    ILogger<RecipeLeaseBreakerSearchBackgroundTask> logger,
    SearchExporterMetrics metrics
) : ISearchBackgroundTask
{
    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer periodicTimer = new(TimeSpan.FromMinutes(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int brokenLeases = await repo.BreakLeasesAsync(
                    TimeSpan.FromMinutes(10),
                    TimeSpan.FromMinutes(10),
                    stoppingToken
                );
                if (brokenLeases > 0)
                {
                    metrics.LeasesBroken(brokenLeases);

                    // leases broken here may have been holding back pending extraction or
                    // deletion work; wake both loops instead of waiting on their idle timeout
                    repo.SignalExtractionWork();
                    repo.SignalDeletionWork();
                }

                await periodicTimer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // exit on shutdown
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskLeaseBreaker);
                logger.Error_LeaseBreakingFailed(ex);
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
