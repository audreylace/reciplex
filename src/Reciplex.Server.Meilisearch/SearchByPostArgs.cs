namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Args for running a search by post
/// </summary>
public class SearchByPostArgs
{
    /// <summary>
    /// The supplied search string to pass to the search index
    /// </summary>
    public required string SearchString { get; set; }

    /// <summary>
    /// Built out filter string sanitized if supplied by a user
    /// </summary>
    public string? FilterString { get; set; }

    /// <summary>
    /// The number of documents to retrieve
    /// </summary>
    public int? Limit { get; set; }

    /// <summary>
    /// The offset from the first result
    /// </summary>
    public int? Offset { get; set; }

    /// <summary>
    /// The list of properties to return from each search document
    /// </summary>
    public List<string>? AttributesToRetrieve { get; set; }

    /// <summary>
    /// Set of attributes to search on. If not specified, all attributes in the document are searched including
    /// internal meta data properties.
    /// </summary>
    public List<string>? AttributesToSearchOn { get; set; }
}
