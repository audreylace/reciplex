using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// exports recipes with changes to the search index
/// </summary>
/// <param name="exportStatusRepository">repository holding rows tracking search export status</param>
/// <param name="options">search options</param>
/// <param name="tagProvider">generates random tag</param>
/// <param name="logger">hosted service logger</param>
/// <param name="notifyService">notifies when recipes have changed</param>
/// <param name="searchExporterStrategy">strategy for exporting recipes to the search index</param>
/// <param name="metrics">metrics for the search background tasks</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class ChangedRecipeExporterSearchBackgroundTask(
    IRecipeSearchExportStatusRepository exportStatusRepository,
    IOptions<SearchExporterOptions> options,
    IConcurrencyTagProvider tagProvider,
    ILogger<ChangedRecipeExporterSearchBackgroundTask> logger,
    RecipeSearchIndexExporterStrategy searchExporterStrategy,
    SearchExporterMetrics metrics,
    TimeProvider timeProvider
) : ISearchBackgroundTask
{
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
            await exportStatusRepository.WaitForExtractionWorkAsync(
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
                string leaseToken = tagProvider.NextTag();
                List<long> rowIds = await exportStatusRepository.GetPendingRecordsAsync(
                    options.Value.SearchExportBatchSize,
                    20,
                    stoppingToken
                );
                if (rowIds.Count > 0)
                {
                    int claimCount = await exportStatusRepository.ClaimLeasesAsync(
                        rowIds,
                        leaseToken,
                        TimeSpan.FromMinutes(5),
                        stoppingToken
                    );
                    if (claimCount > 0)
                    {
                        await searchExporterStrategy.ExportRowsAsync(
                            rowIds,
                            leaseToken,
                            20,
                            stoppingToken
                        );
                    }
                }
                else
                {
                    await exportStatusRepository.WaitForExtractionWorkAsync(
                        interval.GetDelay(),
                        stoppingToken
                    );
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // exit background service
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskChangedRecipeExport);
                logger.Error_ChangedRecipeExportLoopFailed(ex);
                await SafeDelay.DelayAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
