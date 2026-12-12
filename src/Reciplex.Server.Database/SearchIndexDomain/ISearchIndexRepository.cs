namespace Reciplex.Server.Database.SearchIndexDomain;

/// <summary>
/// Repository for a search index
/// </summary>
public interface ISearchIndexRepository
{
    /// <summary>
    /// Ensures one time setup is complete
    /// </summary>
    /// <param name="ct">async cancellation token</param>
    /// <returns>true on success. false on failure. Search index should be considered offline.</returns>
    public Task<bool> EnsureSetupCompleteAsync(CancellationToken ct);

    /// <summary>
    /// Deletes the search index and waits for the deletion to finish
    /// </summary>
    /// <param name="ct">async cancellation token</param>
    /// <returns>true if the index was deleted or did not exist</returns>
    public Task<bool> DeleteIndexAsync(CancellationToken ct);

    /// <summary>
    /// Upserts a set of documents into the search index as one atomic transaction
    /// </summary>
    /// <param name="args">the upsert arguments</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>true if the batch succeed. False otherwise.</returns>
    public Task<IndexMutationOperationOutcome> UpsertDocumentsAsync(
        UpsertDocumentsInSearchIndexArgs args,
        CancellationToken ct
    );

    /// <summary>
    /// Deletes a set of documents from the index
    /// </summary>
    /// <param name="recipeIds">the set of ids</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>true if the batch succeed. False otherwise.</returns>
    public Task<IndexMutationOperationOutcome> DeleteDocumentsAsync(
        IEnumerable<long> recipeIds,
        CancellationToken ct
    );

    /// <summary>
    /// If the search feature is enabled
    /// </summary>
    /// <returns>true if enabled</returns>
    public bool IsEnabled();

    /// <summary>
    /// Runs a search and returns the index documents
    /// </summary>
    /// <param name="args">args for the search</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>list of search results</returns>
    public Task<List<RecipeBookSearchIndexDocument>> SearchForDocumentsAsync(
        SearchDocumentIndexArgs args,
        CancellationToken ct
    );

    /// <summary>
    /// Runs a search but only returns enough information to locate the source document in the database
    /// </summary>
    /// <param name="args">search args</param>
    /// <param name="ct">cancellation token</param>
    /// <returns>the search pointer</returns>
    public Task<List<SearchIndexDocumentPointer>> SearchForDocumentPointersAsync(
        SearchDocumentIndexArgs args,
        CancellationToken ct
    );
}
