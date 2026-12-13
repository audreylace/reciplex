namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Derives low cardinality metric tags from Meilisearch http requests
/// </summary>
/// <remarks>
/// The configured index uid is inlined into the canonical path; any other index uid is masked
/// as `{uid}` and task ids are masked as `{task}` so the tag cardinality stays bounded.
/// </remarks>
/// <param name="indexUid">the uid of the only index that is inlined into the canonical path; requests against any other index are masked as `{uid}`</param>
public sealed class MeilisearchRequestClassifier(string indexUid)
{
    /// <summary>
    /// Tag name for the requested operation
    /// </summary>
    public const string OperationTag = "reciplex_http.operation";

    /// <summary>
    /// Tag name for the canonical request path
    /// </summary>
    public const string CanonicalPathTag = "reciplex_http.canonical_path";

    /// <summary>
    /// Operation label used when a request does not map to a known operation
    /// </summary>
    private const string Other = "other";

    /// <summary>
    /// Canonical path label used when a request does not map to a known path
    /// </summary>
    private const string OtherPath = "/other";

    /// <summary>
    /// Gets the metric tags for a request
    /// </summary>
    /// <param name="request">the request to classify</param>
    /// <returns>the metric tags</returns>
    public IEnumerable<KeyValuePair<string, string>> GetTags(HttpRequestMessage request)
    {
        (string operation, string canonicalPath) = Classify(request);

        yield return new KeyValuePair<string, string>(OperationTag, operation);
        yield return new KeyValuePair<string, string>(CanonicalPathTag, canonicalPath);
    }

    /// <summary>
    /// Classifies a request into an operation and canonical path
    /// </summary>
    /// <param name="request">the request to classify</param>
    /// <returns>the operation and canonical path for the request</returns>
    private (string Operation, string CanonicalPath) Classify(HttpRequestMessage request)
    {
        Uri? requestUri = request.RequestUri;
        if (requestUri is null || !requestUri.IsAbsoluteUri)
        {
            return (Other, OtherPath);
        }

        string[] segments = requestUri.AbsolutePath.Split(
            '/',
            StringSplitOptions.RemoveEmptyEntries
        );
        int indexesPosition = Array.IndexOf(segments, "indexes");

        if (indexesPosition >= 0)
        {
            return ClassifyIndexes(request.Method, segments, indexesPosition);
        }

        if (segments is ["tasks", _])
        {
            return (request.Method == HttpMethod.Get ? "task.status" : Other, "/tasks/{task}");
        }

        return (Other, OtherPath);
    }

    /// <summary>
    /// Classifies a request whose path contains an index segment
    /// </summary>
    /// <param name="method">the http method of the request</param>
    /// <param name="segments">the path segments of the request</param>
    /// <param name="indexesPosition">the position of the index segment in <paramref name="segments"/></param>
    /// <returns>the operation and canonical path for the request</returns>
    private (string Operation, string CanonicalPath) ClassifyIndexes(
        HttpMethod method,
        string[] segments,
        int indexesPosition
    )
    {
        if (indexesPosition == segments.Length - 1)
        {
            return (method == HttpMethod.Post ? "index.create" : Other, "/indexes");
        }

        string pathIndexUid = segments[indexesPosition + 1];
        string[] rest = segments[(indexesPosition + 2)..];
        string indexSegment = string.Equals(pathIndexUid, indexUid, StringComparison.Ordinal)
            ? indexUid
            : "{uid}";

        return rest switch
        {
            [] => (
                method == HttpMethod.Get ? "index.get"
                : method == HttpMethod.Delete ? "index.delete"
                : Other,
                $"/indexes/{indexSegment}"
            ),
            ["documents"] => (
                method == HttpMethod.Post ? "documents.upsert" : Other,
                $"/indexes/{indexSegment}/documents"
            ),
            ["documents", "delete-batch"] => (
                method == HttpMethod.Post ? "documents.delete" : Other,
                $"/indexes/{indexSegment}/documents/delete-batch"
            ),
            ["settings", "filterable-attributes"] => (
                method == HttpMethod.Get ? "settings.get"
                : method == HttpMethod.Put ? "settings.replace"
                : Other,
                $"/indexes/{indexSegment}/settings/filterable-attributes"
            ),
            ["search"] => (
                method == HttpMethod.Post ? "search" : Other,
                $"/indexes/{indexSegment}/search"
            ),
            _ => (Other, $"/indexes/{indexSegment}/other"),
        };
    }
}
