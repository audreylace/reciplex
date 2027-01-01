using System.Diagnostics.Metrics;

namespace Reciplex.Server.Database;

/// <summary>
/// Metrics emitted by the database deletion background services.
/// </summary>
sealed class DeletionMetrics
{
    /// <summary>
    /// Task label for the recipe deletion hosted service.
    /// </summary>
    public const string TaskRecipeDeletion = "recipe_deletion";

    /// <summary>
    /// Task label for the recipe book deletion worker hosted service.
    /// </summary>
    public const string TaskBookDeletion = "book_deletion";

    /// <summary>
    /// Task label for the user deletion hosted service.
    /// </summary>
    public const string TaskUserDeletion = "user_deletion";

    /// <summary>
    /// Counter of unconfirmed search deletions that were abandoned after their attempts were exhausted.
    /// </summary>
    private readonly Counter<long> _searchDeletionsAbandoned;

    /// <summary>
    /// Counter of unhandled errors caught by a deletion worker.
    /// </summary>
    private readonly Counter<long> _taskErrors;

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="meterFactory">factory used to create the meter shared by these instruments</param>
    public DeletionMetrics(IMeterFactory meterFactory)
    {
        Meter meter = meterFactory.Create("Reciplex.Database.Deletion");
        _searchDeletionsAbandoned = meter.CreateCounter<long>(
            "reciplex.database.search_deletions.abandoned",
            "{row}",
            "Unconfirmed search deletions abandoned after their attempts were exhausted"
        );
        _taskErrors = meter.CreateCounter<long>(
            "reciplex.database.task.errors",
            "{error}",
            "Unhandled errors caught by a database deletion worker"
        );
    }

    /// <summary>
    /// Records unconfirmed search deletions abandoned after their attempts were exhausted.
    /// </summary>
    /// <param name="count">number of rows abandoned</param>
    public void SearchDeletionsAbandoned(int count)
    {
        if (count > 0)
        {
            _searchDeletionsAbandoned.Add(count);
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
}
