namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// One of the background tasks in the ensemble used to keep search data between the database
/// and search index in sync.
/// </summary>
interface ISearchBackgroundTask
{
    /// <summary>
    /// Starts the search background task
    /// </summary>
    /// <param name="stoppingToken">async cancellation token. Cancelled when the search background task should stop running.</param>
    Task ExecuteAsync(CancellationToken stoppingToken);
}
