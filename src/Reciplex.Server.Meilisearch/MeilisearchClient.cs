using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.Meilisearch.Responses;

namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Implements <see cref="IMeilisearchClient"/>
/// </summary>
/// <param name="httpClient">the raw .net http client</param>
/// <param name="hostEnvironment">information about the host environment</param>
/// <param name="logger">application logger</param>
public class MeilisearchClient(
    HttpClient httpClient,
    IHostEnvironment hostEnvironment,
    ILogger<MeilisearchClient> logger
) : IMeilisearchClient
{
    /// <summary>
    /// Request for creating an index to the remote
    /// </summary>
    /// <param name="Uid">the id of the index</param>
    /// <param name="PrimaryKey">the name of the property in the document that serves as the primary key</param>
    sealed record class CreateIndexRequest(string Uid, string PrimaryKey);

    /// <summary>
    /// Pre built json serialization settings for the http wire
    /// </summary>
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Pre built json serialization settings for debug logging
    /// </summary>
    private static readonly JsonSerializerOptions _prettyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>
    /// Creates a new search index
    /// </summary>
    /// <param name="uuid">the id of the search index</param>
    /// <param name="primaryKey">the name of the document property serving as the primary key</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>result from the search index</returns>
    public async Task<MeilisearchTaskResponse> CreateIndexAsync(
        string uuid,
        string primaryKey,
        CancellationToken ct
    )
    {
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            "indexes",
            new CreateIndexRequest(uuid, primaryKey),
            _options,
            ct
        );

        return await DecodeTaskResponse(response, ct);
    }

    /// <inheritdoc />
    public async Task<MeilisearchTaskResponse?> DeleteIndexAsync(
        string indexUid,
        CancellationToken ct
    )
    {
        using HttpResponseMessage response = await httpClient.DeleteAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}",
            ct
        );

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        return await DecodeTaskResponse(response, ct);
    }

    /// <summary>
    /// Common logic to decode a task response from the search index
    /// </summary>
    /// <param name="response">the http response</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>decoded task response from the search index</returns>
    private static async Task<MeilisearchTaskResponse> DecodeTaskResponse(
        HttpResponseMessage response,
        CancellationToken ct
    )
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Accepted)
        {
            return await ReadJsonOrThrow<MeilisearchTaskResponse>(response, ct);
        }
        throw CreateUnhandledStatusCodeException(response);
    }

    /// <summary>
    /// Throws a http exception via a call to <see cref="HttpResponseMessage.EnsureSuccessStatusCode"/>
    /// or returns <see cref="MeilisearchApiException"/> based on the status of <paramref name="response"/>.
    /// </summary>
    /// <param name="response">the http response to generate the exception from</param>
    /// <returns>the built exception</returns>
    private static MeilisearchApiException CreateUnhandledStatusCodeException(
        HttpResponseMessage response
    )
    {
        // throw on failure
        response.EnsureSuccessStatusCode();

        // if we are here we got something that is a success but we don't know how to handle
        return new MeilisearchApiException(
            $"got back unexpected status code {response.StatusCode}"
        );
    }

    /// <summary>
    /// Throws if an index operation takes action against a non-existent index
    /// </summary>
    /// <param name="response">the response to operate against</param>
    /// <param name="indexUid">the id of the search index</param>
    /// <exception cref="SearchIndexDoesNotExistException">the exception thrown when the index is not found</exception>
    private static void ThrowIfIndexNotFound(HttpResponseMessage response, string indexUid)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new SearchIndexDoesNotExistException(indexUid);
        }
    }

    /// <summary>
    /// Decodes the json from <paramref name="response"/> throwing if the json parser
    /// returns null.
    /// </summary>
    /// <typeparam name="T">the type to decode the json into</typeparam>
    /// <param name="response">the http response to decode json from</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>A value of type <typeparamref name="T"/>/returns>
    /// <exception cref="MeilisearchApiException">thrown when the json parser returns null</exception>
    private static async Task<T> ReadJsonOrThrow<T>(
        HttpResponseMessage response,
        CancellationToken ct
    )
    {
        return await response.Content.ReadFromJsonAsync<T>(_options, ct)
            ?? throw new MeilisearchApiException("response unexpectedly decoded to null");
    }

    /// <inheritdoc />
    public async Task<MeilisearchTaskResponse> DeleteDocumentsAsync<T>(
        string indexUid,
        IEnumerable<T> documentIds,
        CancellationToken ct
    )
    {
        var idsAsArray = documentIds.ToArray();
        if (hostEnvironment.IsDevelopment() && logger.IsEnabled(LogLevel.Information))
        {
#pragma warning disable CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
            logger.LogInformation(
                "Deleting documents in index '{Index}': \n{Json}",
                indexUid,
                JsonSerializer.Serialize(idsAsArray, _prettyJsonOptions)
            );
#pragma warning restore CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
        }

        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}/documents/delete-batch",
            idsAsArray,
            _options,
            ct
        );

        ThrowIfIndexNotFound(response, indexUid);

        return await DecodeTaskResponse(response, ct);
    }

    /// <inheritdoc />
    public async Task<GetIndexResponse?> GetIndexAsync(string indexUid, CancellationToken ct)
    {
        using HttpResponseMessage response = await httpClient.GetAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}",
            ct
        );

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        return await ReadJsonOrThrow<GetIndexResponse>(response, ct);
    }

    /// <inheritdoc />
    public async Task<TaskStatusResponse?> GetTaskStatusAsync(long taskId, CancellationToken ct)
    {
        using HttpResponseMessage response = await httpClient.GetAsync(
            $"tasks/{taskId.ToString(CultureInfo.InvariantCulture)}",
            ct
        );

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        return await ReadJsonOrThrow<TaskStatusResponse>(response, ct);
    }

    /// <inheritdoc />
    public async Task<MeilisearchTaskResponse> UpsertDocumentsAsync<T>(
        string indexUid,
        IEnumerable<T> documents,
        CancellationToken ct
    )
        where T : class
    {
        var documentArray = documents.ToArray();
        if (hostEnvironment.IsDevelopment() && logger.IsEnabled(LogLevel.Information))
        {
#pragma warning disable CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
            logger.LogInformation(
                "Upsert documents in index '{Index}': \n{Json}",
                indexUid,
                JsonSerializer.Serialize(documentArray, _prettyJsonOptions)
            );
#pragma warning restore CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
        }

        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}/documents",
            documentArray,
            _options,
            ct
        );

        ThrowIfIndexNotFound(response, indexUid);

        return await DecodeTaskResponse(response, ct);
    }

    /// <inheritdoc />
    public async Task<TaskStatusResponse?> WaitForTaskCompletionAsync(
        long taskId,
        CancellationToken ct,
        TimeSpan? pollFrequency = null
    )
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var response = await GetTaskStatusAsync(taskId, ct);
            if (response == null || response.IsTerminal())
            {
                return response;
            }
            await Task.Delay(pollFrequency ?? TimeSpan.FromMilliseconds(100), ct);
        }
    }

    /// <inheritdoc />
    public async Task<TaskStatusResponse?> UpsertDocumentsAndWaitAsync<T>(
        string indexUid,
        IEnumerable<T> documents,
        CancellationToken ct
    )
        where T : class
    {
        MeilisearchTaskResponse result = await UpsertDocumentsAsync(indexUid, documents, ct);

        TaskStatusResponse? taskStatus = await WaitForTaskCompletionAsync(result.TaskUid, ct);

        return taskStatus;
    }

    /// <inheritdoc />
    public async Task<MeilisearchTaskResponse> ReplaceFilterableAttributesAsync(
        string indexUid,
        IEnumerable<string> attributes,
        CancellationToken ct
    )
    {
        var attributesAsArray = attributes.ToArray();
        if (hostEnvironment.IsDevelopment() && logger.IsEnabled(LogLevel.Information))
        {
#pragma warning disable CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
            logger.LogInformation(
                "Updating '{Index}' index filter attributes: \n{Json}",
                indexUid,
                JsonSerializer.Serialize(attributesAsArray, _prettyJsonOptions)
            );
#pragma warning restore CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
        }

        using HttpResponseMessage response = await httpClient.PutAsJsonAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}/settings/filterable-attributes",
            attributesAsArray,
            _options,
            ct
        );

        ThrowIfIndexNotFound(response, indexUid);

        return await DecodeTaskResponse(response, ct);
    }

    /// <inheritdoc />
    public async Task<MeiliFilterAttributes?> GetFilterableAttributesAsync(
        string indexUid,
        CancellationToken ct
    )
    {
        using HttpResponseMessage response = await httpClient.GetAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}/settings/filterable-attributes",
            ct
        );

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.OK)
        {
            return await ReadJsonOrThrow<MeiliFilterAttributes>(response, ct);
        }

        throw CreateUnhandledStatusCodeException(response);
    }

    /// <inheritdoc />
    public async Task<SearchQueryResponse<TIndexDocument>?> SearchByPostAsync<TIndexDocument>(
        string indexUid,
        SearchByPostArgs args,
        CancellationToken ct
    )
    {
        var body = new SearchQueryRequestBody()
        {
            Filter = args.FilterString,
            SearchString = args.SearchString,
            Limit = args.Limit is null || args.Limit is <= 0 ? null : args.Limit,
            Offset = args.Offset is null || args.Offset is <= 0 ? null : args.Offset,
            AttributesToRetrieve =
                args.AttributesToRetrieve is null || args.AttributesToRetrieve.Count < 1
                    ? null
                    : args.AttributesToRetrieve,
            AttributesToSearchOn =
                args.AttributesToSearchOn is null || args.AttributesToSearchOn.Count < 1
                    ? null
                    : args.AttributesToSearchOn,
        };

        if (hostEnvironment.IsDevelopment() && logger.IsEnabled(LogLevel.Information))
        {
#pragma warning disable CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
            logger.LogInformation(
                "Searching index '{Index}': \n{Json}",
                indexUid,
                JsonSerializer.Serialize(body, _prettyJsonOptions)
            );
#pragma warning restore CA1848 // Use the LoggerMessage delegates - suppress because this is for development only
        }

        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            $"indexes/{Uri.EscapeDataString(indexUid)}/search",
            body,
            _options,
            ct
        );

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.OK)
        {
            return await ReadJsonOrThrow<SearchQueryResponse<TIndexDocument>>(response, ct);
        }

        throw CreateUnhandledStatusCodeException(response);
    }
}
