using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter.HostedServices;

/// <summary>
/// Syncs recipe and recipe book changes to the search index.
/// </summary>
/// <param name="searchBackgroundTasks">set of tasks to run</param>
/// <param name="searchIndexRepository">repository tracking the status of search synchronization</param>
/// <param name="options">search options</param>
/// <param name="logger">Logger for this instance</param>
/// <param name="metrics">metrics for the search background tasks</param>
/// <param name="timeProvider">time provider for scheduling</param>
sealed class RecipeSearchHostedBackgroundService(
    IEnumerable<ISearchBackgroundTask> searchBackgroundTasks,
    ISearchIndexRepository searchIndexRepository,
    IOptions<SearchExporterOptions> options,
    ILogger<RecipeSearchHostedBackgroundService> logger,
    SearchExporterMetrics metrics,
    TimeProvider timeProvider
) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enable)
        {
            return;
        }

        JitteredInterval interval = new(
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(10),
            timeProvider
        );
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await searchIndexRepository.EnsureSetupCompleteAsync(stoppingToken))
                {
                    await RunTasksAndCheckAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // shutdown of host
            }
            catch (Exception ex)
            {
                metrics.TaskError(SearchExporterMetrics.TaskSearchMonitorLoop);
                logger.Error_MainLoopCaughtException(ex);
            }

            try
            {
                await interval.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task RunTasksAndCheckAsync(CancellationToken ct)
    {
        using CancellationTokenSource cancellationTokenSource =
            CancellationTokenSource.CreateLinkedTokenSource(ct);
        List<Task> backgroundTasks = [];
        try
        {
            foreach (var task in searchBackgroundTasks)
            {
                backgroundTasks.Add(task.ExecuteAsync(cancellationTokenSource.Token));
            }

            if (backgroundTasks.Count > 0)
            {
                await Task.WhenAny(backgroundTasks);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            metrics.TaskError(SearchExporterMetrics.TaskSearchMonitorTask);
            logger.Error_SearchIndexMonitorThrew(ex);
        }
        finally
        {
            await cancellationTokenSource.CancelAsync();
            foreach (var task in backgroundTasks)
            {
                try
                {
                    await task;
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    metrics.TaskError(SearchExporterMetrics.TaskSearchMonitorTask);
                    logger.Error_MainLoopCaughtException(ex);
                }
            }
        }
    }
}
