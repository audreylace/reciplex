using System.Text.Json.Serialization;

namespace Reciplex.Server.Meilisearch.Responses;

/// <summary>
/// Response describing the status of a task
/// </summary>
public class TaskStatusResponse
{
    /// <summary>
    /// the id of the task
    /// </summary>
    public required long Uid { get; init; }

    /// <summary>
    /// the status of the task
    /// </summary>
    public required MeilisearchTaskStatus Status { get; init; }

    /// <summary>
    /// the unique id of the index
    /// </summary>
    public string? IndexUid { get; init; }

    /// <summary>
    /// the time the task was enqueued at
    /// </summary>
    public DateTimeOffset EnqueuedAt { get; init; }

    /// <summary>
    /// the kind of task
    /// </summary>
    [JsonPropertyName("type")]
    public MeilisearchTaskKind Kind { get; init; }

    /// <summary>
    /// Throws if the task does not represent a success. <paramref name="response"/> with a null value is considered a failure.
    /// </summary>
    /// <param name="response">the response to check</param>
    /// <returns><paramref name="response"/> if the task represents a success/returns>
    public static TaskStatusResponse ThrowIfNotSuccess(TaskStatusResponse? response)
    {
        if (response is null)
        {
            throw MakeMeilisearchApiException();
        }
        response.EnsureSuccess();
        return response;
    }

    /// <summary>
    /// Throws if the instance does not represent a success
    /// </summary>
    public void EnsureSuccess()
    {
        if (Status == MeilisearchTaskStatus.Succeeded)
        {
            return;
        }
        throw MakeMeilisearchApiException();
    }

    /// <summary>
    /// Factory method to build a <see cref="MeilisearchApiException"/>
    /// </summary>
    /// <returns></returns>
    private static MeilisearchApiException MakeMeilisearchApiException()
    {
        return new MeilisearchApiException("task does not represent success");
    }

    /// <summary>
    /// Returns if a task is terminal
    /// </summary>
    /// <returns>true if the task is terminal. false otherwise.</returns>
    public bool IsTerminal()
    {
        return Status == MeilisearchTaskStatus.Succeeded
            || Status == MeilisearchTaskStatus.Canceled
            || Status == MeilisearchTaskStatus.Failed;
    }
}
