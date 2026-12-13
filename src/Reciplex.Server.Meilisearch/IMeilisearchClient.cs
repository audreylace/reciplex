using Reciplex.Server.Meilisearch.Responses;

namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Wraps a http client for communicating with the remote Meilisearch server
/// </summary>
public interface IMeilisearchClient
{
    /// <summary>
    /// Gets an index by its name or returns null if the index does not exist.
    /// </summary>
    /// <param name="indexUid">the index id</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>info about the index if found or null otherwise</returns>
    public Task<GetIndexResponse?> GetIndexAsync(string indexUid, CancellationToken ct);

    /// <summary>
    /// Creates a new search index
    /// </summary>
    /// <param name="uuid">the id of the search index</param>
    /// <param name="primaryKey">the name of the property attached to the document representing the primary key of the document</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the response from the search index</returns>
    public Task<MeilisearchTaskResponse> CreateIndexAsync(
        string uuid,
        string primaryKey,
        CancellationToken ct
    );

    /// <summary>
    /// Deletes an index. The deletion runs asynchronously on the remote and must be
    /// awaited with <see cref="WaitForTaskCompletionAsync"/>.
    /// </summary>
    /// <param name="indexUid">the index id</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the deletion task, or null if the index does not exist</returns>
    public Task<MeilisearchTaskResponse?> DeleteIndexAsync(string indexUid, CancellationToken ct);

    /// <summary>
    /// Adds or replaces documents in an index
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="indexUid">the index to operate on</param>
    /// <param name="documents">documents to create or replace</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the result throwing on failure or if the index does not exist</returns>
    public Task<MeilisearchTaskResponse> UpsertDocumentsAsync<T>(
        string indexUid,
        IEnumerable<T> documents,
        CancellationToken ct
    )
        where T : class;

    /// <summary>
    /// Adds documents to the index and waits on the task to become terminal polling the index
    /// </summary>
    /// <typeparam name="T">the shape of the document</typeparam>
    /// <param name="indexUid">the index to operate on</param>
    /// <param name="documents">the set of documents to add</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the final response or null if for some reason the task stops existing</returns>
    public Task<TaskStatusResponse?> UpsertDocumentsAndWaitAsync<T>(
        string indexUid,
        IEnumerable<T> documents,
        CancellationToken ct
    )
        where T : class;

    /// <summary>
    /// Post a batch operation to delete a set of documents
    /// </summary>
    /// <param name="indexUid">the index to operate on</param>
    /// <param name="documentIds">documents to create or replace</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the result throwing on failure or if the index does not exist</returns>
    public Task<MeilisearchTaskResponse> DeleteDocumentsAsync<T>(
        string indexUid,
        IEnumerable<T> documentIds,
        CancellationToken ct
    );

    /// <summary>
    /// Gets status of a task
    /// </summary>
    /// <param name="taskId">the id of the task</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the status of the task or null if a task with <paramref name="taskId"/> does not exist</returns>
    public Task<TaskStatusResponse?> GetTaskStatusAsync(long taskId, CancellationToken ct);

    /// <summary>
    /// Polls a task until terminal completion
    /// </summary>
    /// <param name="taskId">the id of the task</param>
    /// <param name="ct">async cancellation token</param>
    /// <param name="pollFrequency">optional value to change the frequency of polling</param>
    /// <returns>the status of the task or null if a task with <paramref name="taskId"/> does not exist</returns>
    public Task<TaskStatusResponse?> WaitForTaskCompletionAsync(
        long taskId,
        CancellationToken ct,
        TimeSpan? pollFrequency = null
    );

    /// <summary>
    /// Updates the filter attributes attached to the search index
    /// </summary>
    /// <param name="indexUid">the id of the index</param>
    /// <param name="attributes">the set of attributes. Will replace the existing attributes attached to the index.</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the task representing the update of the search index</returns>
    public Task<MeilisearchTaskResponse> ReplaceFilterableAttributesAsync(
        string indexUid,
        IEnumerable<string> attributes,
        CancellationToken ct
    );

    /// <summary>
    /// Gets the filter attributes of the index
    /// </summary>
    /// <param name="indexUid">the id of the index</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>the attributes attached to the index or null if the index does not exist</returns>
    public Task<MeiliFilterAttributes?> GetFilterableAttributesAsync(
        string indexUid,
        CancellationToken ct
    );

    /// <summary>
    /// Runs a complex search via the post endpoint
    /// </summary>
    /// <param name="indexUid">the index id</param>
    /// <param name="args">search args</param>
    /// <param name="ct">async cancellation token</param>
    /// <typeparam name="TIndexDocument">shape of the index document</typeparam>
    /// <returns>the search result or null if the index is not found</returns>
    public Task<SearchQueryResponse<TIndexDocument>?> SearchByPostAsync<TIndexDocument>(
        string indexUid,
        SearchByPostArgs args,
        CancellationToken ct
    );
}
