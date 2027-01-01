using System.Diagnostics.Metrics;

namespace Reciplex.Server.SearchExporter.SearchBackgroundTasks;

/// <summary>
/// Metrics emitted by the search background tasks.
/// </summary>
sealed class SearchExporterMetrics
{
    /// <summary>
    /// Operation label for upserting documents into the search index.
    /// </summary>
    public const string OperationUpsert = "upsert";

    /// <summary>
    /// Operation label for deleting documents from the search index.
    /// </summary>
    public const string OperationDelete = "delete";

    /// <summary>
    /// Task label for the changed recipe export background task.
    /// </summary>
    public const string TaskChangedRecipeExport = "changed_recipe_export";

    /// <summary>
    /// Task label for the rows deletion background task.
    /// </summary>
    public const string TaskRowsDeletion = "rows_deletion";

    /// <summary>
    /// Task label for the lease breaker background task.
    /// </summary>
    public const string TaskLeaseBreaker = "lease_breaker";

    /// <summary>
    /// Task label for the background task marking rows that exhausted their delete attempts.
    /// </summary>
    public const string TaskMaxRetryPurge = "max_retry_purge";

    /// <summary>
    /// Task label for the search monitor loop in the recipe search hosted service.
    /// </summary>
    public const string TaskSearchMonitorLoop = "search_monitor_loop";

    /// <summary>
    /// Task label for a search monitor task spawned by the recipe search hosted service.
    /// </summary>
    public const string TaskSearchMonitorTask = "search_monitor_task";

    /// <summary>
    /// Task label for the purge marked for deletion hosted service.
    /// </summary>
    public const string TaskPurgeMarkedForDeletion = "purge_marked_for_deletion";

    /// <summary>
    /// Reason label for tracker rows marked deleted because deletion retries were exhausted.
    /// </summary>
    public const string PurgeReasonMaxDeleteAttempts = "max_delete_attempts";

    /// <summary>
    /// Reason label for tracker rows marked deleted because search is disabled.
    /// </summary>
    public const string PurgeReasonSearchDisabled = "search_disabled";

    /// <summary>
    /// Counter of search export leases abandoned by a worker that stopped renewing them.
    /// </summary>
    private readonly Counter<long> _leasesBroken;

    /// <summary>
    /// Counter of batches the index task rejected, forcing a per-row retry to isolate the bad rows.
    /// </summary>
    private readonly Counter<long> _batchesPoisoned;

    /// <summary>
    /// Counter of search index rows the index rejected on their own after a batch was poisoned.
    /// </summary>
    private readonly Counter<long> _rowsFailed;

    /// <summary>
    /// Counter of search export tracker rows marked deleted while retaining the tracker row.
    /// </summary>
    private readonly Counter<long> _rowsPurged;

    /// <summary>
    /// Counter of unhandled errors caught by a search background task.
    /// </summary>
    private readonly Counter<long> _taskErrors;

    /// <summary>
    /// Histogram of time spent in a Meilisearch mutation call, including its task wait.
    /// </summary>
    private readonly Histogram<double> _operationDuration;

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="meterFactory">factory used to create the meter shared by these instruments</param>
    public SearchExporterMetrics(IMeterFactory meterFactory)
    {
        Meter meter = meterFactory.Create("Reciplex.SearchExporter");
        _leasesBroken = meter.CreateCounter<long>(
            "reciplex.search_exporter.leases.broken",
            "{lease}",
            "Search export leases abandoned by a worker that stopped renewing them"
        );
        _batchesPoisoned = meter.CreateCounter<long>(
            "reciplex.search_exporter.batches.poisoned",
            "{batch}",
            "Batches the index task rejected, forcing a per-row retry to isolate the bad rows"
        );
        _rowsFailed = meter.CreateCounter<long>(
            "reciplex.search_exporter.rows.failed",
            "{row}",
            "Search index rows the index rejected on their own, after a batch was poisoned"
        );
        _rowsPurged = meter.CreateCounter<long>(
            "reciplex.search_exporter.rows.purged",
            "{row}",
            "Search export tracker rows marked deleted while the tracker row is retained"
        );
        _taskErrors = meter.CreateCounter<long>(
            "reciplex.search_exporter.task.errors",
            "{error}",
            "Unhandled errors caught by a search background task"
        );
        _operationDuration = meter.CreateHistogram<double>(
            "reciplex.search_exporter.operation.duration",
            "s",
            "Time spent in a Meilisearch mutation call, including its task wait",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [0.1, 0.5, 1, 5, 10, 30],
            }
        );
    }

    /// <summary>
    /// Records a batch the index task rejected for <paramref name="operation"/>.
    /// </summary>
    /// <param name="operation">the operation whose batch was rejected</param>
    public void BatchPoisoned(string operation)
    {
        _batchesPoisoned.Add(1, new KeyValuePair<string, object?>("operation", operation));
    }

    /// <summary>
    /// Records rows the index rejected individually for <paramref name="operation"/>.
    /// </summary>
    /// <param name="operation">the operation that failed</param>
    /// <param name="count">number of rows</param>
    public void RowsFailed(string operation, int count)
    {
        if (count > 0)
        {
            _rowsFailed.Add(count, new KeyValuePair<string, object?>("operation", operation));
        }
    }

    /// <summary>
    /// Records leases broken because their worker stopped renewing them.
    /// </summary>
    /// <param name="count">number of leases</param>
    public void LeasesBroken(int count)
    {
        if (count > 0)
        {
            _leasesBroken.Add(count);
        }
    }

    /// <summary>
    /// Records tracker rows marked deleted for the given <paramref name="reason"/>.
    /// </summary>
    /// <param name="reason">why the rows were marked deleted</param>
    /// <param name="count">number of rows</param>
    public void RowsPurged(string reason, int count)
    {
        if (count > 0)
        {
            _rowsPurged.Add(count, new KeyValuePair<string, object?>("reason", reason));
        }
    }

    /// <summary>
    /// Records an unhandled error for <paramref name="task"/>.
    /// </summary>
    /// <param name="task">the task that caught the error</param>
    public void TaskError(string task)
    {
        _taskErrors.Add(1, new KeyValuePair<string, object?>("task", task));
    }

    /// <summary>
    /// Records the duration of a Meilisearch mutation <paramref name="operation"/>.
    /// </summary>
    /// <param name="operation">the mutation operation</param>
    /// <param name="duration">time spent in the operation</param>
    public void OperationDuration(string operation, TimeSpan duration)
    {
        _operationDuration.Record(
            duration.TotalSeconds,
            new KeyValuePair<string, object?>("operation", operation)
        );
    }
}
