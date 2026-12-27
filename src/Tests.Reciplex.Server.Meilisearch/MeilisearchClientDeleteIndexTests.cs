using System.Net;
using System.Text;
using FakeItEasy;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Meilisearch;
using Reciplex.Server.Meilisearch.Responses;

namespace Tests.Reciplex.Server.Meilisearch;

public sealed class MeilisearchClientDeleteIndexTests
{
    private const string AcceptedResponse = """
        {
          "taskUid": 7,
          "indexUid": "dev-recipeBooks",
          "status": "enqueued",
          "type": "indexDeletion",
          "enqueuedAt": "2026-12-12T00:00:00Z"
        }
        """;

    [Fact]
    public async Task DeleteIndexAsync_ExistingIndex_SendsDeleteRequest()
    {
        StubHttpMessageHandler handler = new(HttpStatusCode.Accepted, AcceptedResponse);

        await CreateClient(handler).DeleteIndexAsync("dev-recipeBooks", CancellationToken.None);

        Assert.Equal(HttpMethod.Delete, handler.LastRequest?.Method);
        Assert.Equal(
            "http://localhost:7700/indexes/dev-recipeBooks",
            handler.LastRequest?.RequestUri?.ToString()
        );
    }

    [Fact]
    public async Task DeleteIndexAsync_ExistingIndex_ReturnsTaskResponse()
    {
        StubHttpMessageHandler handler = new(HttpStatusCode.Accepted, AcceptedResponse);

        MeilisearchTaskResponse? response = await CreateClient(handler)
            .DeleteIndexAsync("dev-recipeBooks", CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(7, response.TaskUid);
        Assert.Equal("dev-recipeBooks", response.IndexUid);
        Assert.Equal(MeilisearchTaskStatus.Enqueued, response.Status);
        Assert.Equal(MeilisearchTaskKind.IndexDeletion, response.TaskKind);
    }

    [Fact]
    public async Task DeleteIndexAsync_MissingIndex_ReturnsNull()
    {
        StubHttpMessageHandler handler = new(HttpStatusCode.NotFound, "");

        MeilisearchTaskResponse? response = await CreateClient(handler)
            .DeleteIndexAsync("dev-recipeBooks", CancellationToken.None);

        Assert.Null(response);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task DeleteIndexAsync_ErrorStatusCode_ThrowsHttpRequestException(
        HttpStatusCode statusCode
    )
    {
        StubHttpMessageHandler handler = new(statusCode, "");

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateClient(handler).DeleteIndexAsync("dev-recipeBooks", CancellationToken.None)
        );
    }

    [Fact]
    public async Task DeleteIndexAsync_OkStatusCode_ThrowsMeilisearchApiException()
    {
        StubHttpMessageHandler handler = new(HttpStatusCode.OK, "");

        await Assert.ThrowsAsync<MeilisearchApiException>(() =>
            CreateClient(handler).DeleteIndexAsync("dev-recipeBooks", CancellationToken.None)
        );
    }

    private static MeilisearchClient CreateClient(HttpMessageHandler handler)
    {
        IHostEnvironment hostEnvironment = A.Fake<IHostEnvironment>();
        A.CallTo(() => hostEnvironment.EnvironmentName).Returns(Environments.Production);

        return new MeilisearchClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost:7700/") },
            hostEnvironment,
            A.Fake<ILogger<MeilisearchClient>>()
        );
    }

    private sealed class StubHttpMessageHandler(HttpStatusCode statusCode, string json)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = request;

            return Task.FromResult(
                new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                }
            );
        }
    }
}
