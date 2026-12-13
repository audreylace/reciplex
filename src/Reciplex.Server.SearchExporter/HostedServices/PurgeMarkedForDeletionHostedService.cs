using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter.HostedServices;

/// <summary>
/// Deletes recipe search status entries that are pending delete when
/// the search feature is off.
/// </summary>
/// <param name="options">application options for search</param>
/// <param name="recipeSearchExportStatusRepository">search status repository</param>
/// <param name="logger">application logger</param>
/// <param name="metrics">metrics for the search background tasks</param>
sealed class PurgeMarkedForDeletionHostedService(
    IOptions<SearchExporterOptions> options,
    IRecipeSearchExportStatusRepository recipeSearchExportStatusRepository,
    ILogger<PurgeMarkedForDeletionHostedService> logger,
    SearchExporterMetrics metrics
) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Enable)
        {
            return;
        }

        logger.Info_Starting();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int purged =
                    await recipeSearchExportStatusRepository.PurgeAllRowsMarkedForDeletionAsync(
                        stoppingToken
                    );

                metrics.RowsPurged(SearchExporterMetrics.PurgeReasonSearchDisabled, purged);
                await recipeSearchExportStatusRepository.WaitForDeletionWorkAsync(
                    TimeSpan.FromMinutes(10),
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
                logger.Error_GotException(ex);
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        logger.Info_Stopping();
    }
}
