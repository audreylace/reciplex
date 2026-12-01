namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Exception thrown when an index does not exist
/// </summary>
/// <param name="indexName">the name of the index that does not exist</param>
public class SearchIndexDoesNotExistException(string indexName)
    : MeilisearchApiException($"index with name {indexName} does not exist", null) { }
