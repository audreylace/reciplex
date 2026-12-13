using Reciplex.Server.Meilisearch;

namespace Tests.Reciplex.Server.Meilisearch;

public sealed class MeilisearchRequestClassifierTests
{
    private const string IndexUid = "dev-recipeBooks";

    [Theory]
    [InlineData("POST", "/indexes", "index.create", "/indexes")]
    [InlineData("GET", "/indexes/dev-recipeBooks", "index.get", "/indexes/dev-recipeBooks")]
    [InlineData("DELETE", "/indexes/dev-recipeBooks", "index.delete", "/indexes/dev-recipeBooks")]
    [InlineData("PUT", "/indexes/dev-recipeBooks", "other", "/indexes/dev-recipeBooks")]
    [InlineData(
        "POST",
        "/indexes/dev-recipeBooks/documents",
        "documents.upsert",
        "/indexes/dev-recipeBooks/documents"
    )]
    [InlineData(
        "GET",
        "/indexes/dev-recipeBooks/documents",
        "other",
        "/indexes/dev-recipeBooks/documents"
    )]
    [InlineData(
        "POST",
        "/indexes/dev-recipeBooks/documents/delete-batch",
        "documents.delete",
        "/indexes/dev-recipeBooks/documents/delete-batch"
    )]
    [InlineData(
        "GET",
        "/indexes/dev-recipeBooks/settings/filterable-attributes",
        "settings.get",
        "/indexes/dev-recipeBooks/settings/filterable-attributes"
    )]
    [InlineData(
        "PUT",
        "/indexes/dev-recipeBooks/settings/filterable-attributes",
        "settings.replace",
        "/indexes/dev-recipeBooks/settings/filterable-attributes"
    )]
    [InlineData(
        "POST",
        "/indexes/dev-recipeBooks/settings/filterable-attributes",
        "other",
        "/indexes/dev-recipeBooks/settings/filterable-attributes"
    )]
    [InlineData(
        "POST",
        "/indexes/dev-recipeBooks/search",
        "search",
        "/indexes/dev-recipeBooks/search"
    )]
    [InlineData(
        "GET",
        "/indexes/dev-recipeBooks/search",
        "other",
        "/indexes/dev-recipeBooks/search"
    )]
    [InlineData(
        "GET",
        "/indexes/dev-recipeBooks/unknown",
        "other",
        "/indexes/dev-recipeBooks/other"
    )]
    [InlineData("GET", "/tasks/42", "task.status", "/tasks/{task}")]
    [InlineData("POST", "/tasks/42", "other", "/tasks/{task}")]
    [InlineData("GET", "/health", "other", "/other")]
    public void GetTags_ReturnsExpectedOperationAndCanonicalPath(
        string method,
        string path,
        string expectedOperation,
        string expectedCanonicalPath
    )
    {
        Dictionary<string, string> tags = GetTags(
            new MeilisearchRequestClassifier(IndexUid),
            method,
            path
        );

        Assert.Equal(expectedOperation, tags[MeilisearchRequestClassifier.OperationTag]);
        Assert.Equal(expectedCanonicalPath, tags[MeilisearchRequestClassifier.CanonicalPathTag]);
    }

    [Theory]
    [InlineData("GET", "/indexes/other-index", "/indexes/{uid}")]
    [InlineData("POST", "/indexes/other-index/documents", "/indexes/{uid}/documents")]
    [InlineData("POST", "/indexes/other-index/search", "/indexes/{uid}/search")]
    [InlineData("GET", "/indexes/other-index/unknown", "/indexes/{uid}/other")]
    public void GetTags_MasksNonAllowlistedIndexUid(string method, string path, string expected)
    {
        Dictionary<string, string> tags = GetTags(
            new MeilisearchRequestClassifier(IndexUid),
            method,
            path
        );

        Assert.Equal(expected, tags[MeilisearchRequestClassifier.CanonicalPathTag]);
        Assert.DoesNotContain("other-index", tags[MeilisearchRequestClassifier.CanonicalPathTag]);
        Assert.False(tags.ContainsKey("reciplex_http.index_uid"));
    }

    [Fact]
    public void GetTags_HandlesPathWithoutTrailingSlashAndQueryString()
    {
        MeilisearchRequestClassifier classifier = new(IndexUid);

        Dictionary<string, string> createTags = GetTags(classifier, "POST", "/indexes");
        Assert.Equal("index.create", createTags[MeilisearchRequestClassifier.OperationTag]);
        Assert.Equal("/indexes", createTags[MeilisearchRequestClassifier.CanonicalPathTag]);

        Dictionary<string, string> searchTags = GetTags(
            classifier,
            "POST",
            "/indexes/dev-recipeBooks/search?q=pie&limit=10"
        );
        Assert.Equal("search", searchTags[MeilisearchRequestClassifier.OperationTag]);
        Assert.Equal(
            "/indexes/dev-recipeBooks/search",
            searchTags[MeilisearchRequestClassifier.CanonicalPathTag]
        );
        Assert.DoesNotContain("pie", searchTags[MeilisearchRequestClassifier.CanonicalPathTag]);
    }

    [Fact]
    public void GetTags_ReturnsOtherWhenRequestUriIsNull()
    {
        MeilisearchRequestClassifier classifier = new(IndexUid);
        HttpRequestMessage request = new() { Method = HttpMethod.Get };

        Dictionary<string, string> tags = classifier.GetTags(request).ToDictionary();

        Assert.Equal("other", tags[MeilisearchRequestClassifier.OperationTag]);
        Assert.Equal("/other", tags[MeilisearchRequestClassifier.CanonicalPathTag]);
    }

    [Fact]
    public void GetTags_ReturnsOtherWhenRequestUriIsRelative()
    {
        MeilisearchRequestClassifier classifier = new(IndexUid);
        HttpRequestMessage request = new(
            HttpMethod.Get,
            new Uri("/indexes/dev-recipeBooks", UriKind.Relative)
        );

        Dictionary<string, string> tags = classifier.GetTags(request).ToDictionary();

        Assert.Equal("other", tags[MeilisearchRequestClassifier.OperationTag]);
        Assert.Equal("/other", tags[MeilisearchRequestClassifier.CanonicalPathTag]);
    }

    private static Dictionary<string, string> GetTags(
        MeilisearchRequestClassifier classifier,
        string method,
        string path
    )
    {
        HttpRequestMessage request = new(
            new HttpMethod(method),
            new Uri($"http://localhost:7700{path}")
        );

        return classifier.GetTags(request).ToDictionary();
    }
}
