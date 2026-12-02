namespace Reciplex.Server.Meilisearch.Responses;

/// <summary>
/// Response from the search index to a request to describe an index
/// </summary>
public class GetIndexResponse
{
    /// <summary>
    /// the id of the index
    /// </summary>
    public required string Uid { get; init; }

    /// <summary>
    /// the name of the document property serving as the documents primary key
    /// </summary>
    public required string PrimaryKey { get; init; }

    /// <summary>
    /// the time the index was created at
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// the time the index was last updated at
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
