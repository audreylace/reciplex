using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Meilisearch;
using Reciplex.Server.Meilisearch.Responses;
using Reciplex.Server.SearchExporter.Loggers;
using Reciplex.Server.SearchExporter.Options;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter.Repositories;

/// <summary>
/// Implements <see cref="ISearchIndexRepository"/>
/// </summary>
/// <param name="searchClient">client for calling the remote</param>
/// <param name="logger">service logger</param>
/// <param name="options">application options</param>
/// <param name="metrics">metrics for the search background tasks</param>
sealed class MeilisearchIndexRepository(
    IMeilisearchClient searchClient,
    ILogger<MeilisearchIndexRepository> logger,
    IOptions<SearchExporterOptions> options,
    SearchExporterMetrics metrics
) : ISearchIndexRepository
{
    #region Constants

    /// <summary>
    /// Recipe search index name without any configured prefix
    /// </summary>
    private const string RecipesSearchIndexBaseUid = "recipeBooks";

    /// <summary>
    /// The primary key for the recipe search index
    /// </summary>
    private const string SearchIndexPrimaryKeyPropertyName = "id";

    #endregion Constants

    /// <summary>
    /// Recipe search index name including the configured partition prefix
    /// </summary>
    private string RecipesSearchIndexUid =>
        $"{options.Value.IndexPrefix}{RecipesSearchIndexBaseUid}";

    #region ISearchIndexRepository Implementation

    /// <inheritdoc />
    public async Task<IndexMutationOperationOutcome> DeleteDocumentsAsync(
        IEnumerable<long> rowIds,
        CancellationToken ct
    )
    {
        HashSet<long> idSet = [.. rowIds];

        if (idSet.Count < 1)
        {
            return IndexMutationOperationOutcome.Success;
        }

        long start = Stopwatch.GetTimestamp();
        try
        {
            MeilisearchTaskResponse deleteTask = await searchClient.DeleteDocumentsAsync(
                RecipesSearchIndexUid,
                rowIds,
                ct
            );

            TaskStatusResponse? taskStatus = await searchClient.WaitForTaskCompletionAsync(
                deleteTask.TaskUid,
                ct
            );

            if (taskStatus is null)
            {
                logger.Error_RecipeDeleteBatchFailed(deleteTask.TaskUid);
                return IndexMutationOperationOutcome.Error;
            }
            if (taskStatus.Status != MeilisearchTaskStatus.Succeeded)
            {
                logger.Error_RecipeDeleteBatchFailed(deleteTask.TaskUid, taskStatus.Status);
                return IndexMutationOperationOutcome.BatchFailed;
            }

            return IndexMutationOperationOutcome.Success;
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.Error_RecipeDeleteBatchFailed(ex);
            return IndexMutationOperationOutcome.Error;
        }
        finally
        {
            metrics.OperationDuration(
                SearchExporterMetrics.OperationDelete,
                Stopwatch.GetElapsedTime(start)
            );
        }
    }

    /// <inheritdoc />
    public async Task<bool> EnsureSetupCompleteAsync(CancellationToken ct)
    {
        if (!await CreateRecipeIndexIfNeededAsync(ct))
        {
            return false;
        }

        return await UpdateIndexFilterAttributesIfNeededAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteIndexAsync(CancellationToken ct)
    {
        try
        {
            MeilisearchTaskResponse? deleteResponse = await searchClient.DeleteIndexAsync(
                RecipesSearchIndexUid,
                ct
            );

            if (deleteResponse is null)
            {
                return true;
            }

            TaskStatusResponse? deleteTask = await searchClient.WaitForTaskCompletionAsync(
                deleteResponse.TaskUid,
                ct
            );

            if (deleteTask is null)
            {
                logger.Error_SearchIndexDeletionFailed(
                    deleteResponse.TaskUid,
                    RecipesSearchIndexUid
                );
                return false;
            }
            if (deleteTask.Status != MeilisearchTaskStatus.Succeeded)
            {
                logger.Error_SearchIndexDeletionFailed(
                    deleteResponse.TaskUid,
                    deleteTask.Status,
                    RecipesSearchIndexUid
                );
                return false;
            }
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.Error_SearchIndexDeletionFailed(RecipesSearchIndexUid, ex);
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<IndexMutationOperationOutcome> UpsertDocumentsAsync(
        UpsertDocumentsInSearchIndexArgs args,
        CancellationToken ct
    )
    {
        if (args.Documents.Count < 1)
        {
            return IndexMutationOperationOutcome.Success;
        }

        long start = Stopwatch.GetTimestamp();
        try
        {
            MeilisearchTaskResponse upsertResponse = await searchClient.UpsertDocumentsAsync(
                RecipesSearchIndexUid,
                args.Documents.Select(e =>
                    e switch
                    {
                        RecipeSearchDao r => RecipeBookSearchIndexDocument.ForRecipe(
                            r.RowId,
                            r.RecipeId,
                            r.RecipeBookId,
                            r.Name,
                            r.ShortDescription
                        ),
                        RecipeBookSearchDao b => RecipeBookSearchIndexDocument.ForBook(
                            b.RowId,
                            b.RecipeBookId,
                            b.Name,
                            b.ShortDescription
                        ),
                        _ => throw new NotImplementedException(),
                    }
                ),
                ct
            );

            TaskStatusResponse? createTask = await searchClient.WaitForTaskCompletionAsync(
                upsertResponse.TaskUid,
                ct
            );

            if (createTask is null)
            {
                logger.Error_RecipeUpsertBatchFailed(upsertResponse.TaskUid);
                return IndexMutationOperationOutcome.Error;
            }
            if (createTask.Status != MeilisearchTaskStatus.Succeeded)
            {
                logger.Error_RecipeUpsertBatchFailed(upsertResponse.TaskUid, createTask.Status);
                return IndexMutationOperationOutcome.BatchFailed;
            }

            return IndexMutationOperationOutcome.Success;
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.Error_RecipeUpsertBatchFailed(ex);

            return IndexMutationOperationOutcome.Error;
        }
        finally
        {
            metrics.OperationDuration(
                SearchExporterMetrics.OperationUpsert,
                Stopwatch.GetElapsedTime(start)
            );
        }
    }

    /// <inheritdoc />
    public bool IsEnabled() => options.Value.Enable;

    /// <inheritdoc />
    public async Task<List<RecipeBookSearchIndexDocument>> SearchForDocumentsAsync(
        SearchDocumentIndexArgs args,
        CancellationToken ct
    )
    {
        ThrowIfSearchDocumentIndexArgsInvalid(args);

        SearchQueryResponse<RecipeBookSearchIndexDocument>? result =
            await searchClient.SearchByPostAsync<RecipeBookSearchIndexDocument>(
                RecipesSearchIndexUid,
                new()
                {
                    SearchString = args.SearchString,
                    FilterString = BuildFilterString(args),
                    Limit = args.Limit,
                    Offset = args.Offset,
                    AttributesToSearchOn = ["name", "shortDescription"],
                },
                ct
            );

        if (result is null)
        {
            return [];
        }

        return result.Hits;
    }

    /// <summary>
    /// Validates <paramref name="args"/> and throws if they are wrong
    /// </summary>
    /// <param name="args">the argument value to validate</param>
    /// <exception cref="ArgumentException">the exception thrown when <paramref name="args"/> is invalid/exception>
    private static void ThrowIfSearchDocumentIndexArgsInvalid(SearchDocumentIndexArgs args)
    {
        if (args.Limit is not null && args.Limit <= 0)
        {
            throw new ArgumentException(
                "'Limit' must be at least 1 or greater",
                nameof(args),
                null
            );
        }

        if (args.Offset is not null && args.Offset < 0)
        {
            throw new ArgumentException(
                "'Offset' must be at least 0 or greater",
                nameof(args),
                null
            );
        }
    }

    /// <summary>
    /// Constructs a filter string from <paramref name="args"/>
    /// </summary>
    /// <param name="args">the args to construct the filter from</param>
    /// <returns>the constructed filter string</returns>
    private static string BuildFilterString(SearchDocumentIndexArgs args)
    {
        bool setAnd = false;
        StringBuilder filterString = new();
        // builds filter that looks like this:
        //   with books and kind
        // ( kind = 2 ) AND ( recipeBookId = 1 OR recipeBookId = 2 )
        //   without books
        // ( kind = 2 )
        if (
            args.LimitToKind is List<RecipeBookSearchIndexDocumentKind> kindFilter
            && kindFilter.Count > 0
        )
        {
            bool first = true;
            HashSet<RecipeBookSearchIndexDocumentKind> deDuped = [.. args.LimitToKind];
            filterString.Append("( ");
            foreach (long id in args.LimitToKind.Select(v => (long)v))
            {
                if (!first)
                {
                    filterString.Append(" OR ");
                }

                first = false;
                filterString.Append("kind = ");
                filterString.Append(id);
            }
            filterString.Append(" ) ");

            setAnd = true;
        }

        if (args.BookIds?.Count > 0)
        {
            bool first = true;

            if (setAnd)
            {
                filterString.Append(" AND  ");
            }
            filterString.Append(" ( ");
            foreach (long id in args.BookIds)
            {
                if (!first)
                {
                    filterString.Append(" OR ");
                }

                first = false;
                filterString.Append("recipeBookId = ");
                filterString.Append(id);
            }
            filterString.Append(" ) ");
        }

        return filterString.ToString();
    }

    /// <inheritdoc />
    public async Task<List<SearchIndexDocumentPointer>> SearchForDocumentPointersAsync(
        SearchDocumentIndexArgs args,
        CancellationToken ct
    )
    {
        ThrowIfSearchDocumentIndexArgsInvalid(args);

        SearchQueryResponse<SearchIndexDocumentPointerResponse>? result =
            await searchClient.SearchByPostAsync<SearchIndexDocumentPointerResponse>(
                RecipesSearchIndexUid,
                new()
                {
                    SearchString = args.SearchString,
                    FilterString = BuildFilterString(args),
                    Limit = args.Limit,
                    Offset = args.Offset,
                    AttributesToRetrieve = ["id", "recipeId", "recipeBookId", "kind"],
                    AttributesToSearchOn = ["name", "shortDescription"],
                },
                ct
            );

        if (result is null)
        {
            return [];
        }
        List<SearchIndexDocumentPointer> convertedResults = [];
        foreach (SearchIndexDocumentPointerResponse r in result.Hits)
        {
            switch (r.Kind)
            {
                case RecipeBookSearchIndexDocumentKind.RecipeBook:
                    convertedResults.Add(
                        new SearchIndexBookDocumentPointers()
                        {
                            BookId = r.RecipeBookId,
                            RowId = r.Id,
                        }
                    );
                    break;
                case RecipeBookSearchIndexDocumentKind.Recipe:

                    if (r.RecipeId is long rId)
                    {
                        convertedResults.Add(
                            new SearchIndexRecipeDocumentPointers()
                            {
                                BookId = r.RecipeBookId,
                                RecipeId = rId,
                                RowId = r.Id,
                            }
                        );
                    }
                    break;
            }
        }

        return convertedResults;
    }

    #endregion ISearchIndexRepository Implementation

    #region  Private Methods
    private async Task<bool> CreateRecipeIndexIfNeededAsync(CancellationToken ct)
    {
        try
        {
            GetIndexResponse? index = await searchClient.GetIndexAsync(RecipesSearchIndexUid, ct);
            if (index is null)
            {
                MeilisearchTaskResponse createResponse = await searchClient.CreateIndexAsync(
                    RecipesSearchIndexUid,
                    SearchIndexPrimaryKeyPropertyName,
                    ct
                );

                TaskStatusResponse? createTask = await searchClient.WaitForTaskCompletionAsync(
                    createResponse.TaskUid,
                    ct
                );

                if (createTask is null)
                {
                    logger.Error_IndexCreationFailed(
                        createResponse.TaskUid,
                        RecipesSearchIndexUid,
                        SearchIndexPrimaryKeyPropertyName
                    );
                    return false;
                }
                if (createTask.Status != MeilisearchTaskStatus.Succeeded)
                {
                    logger.Error_IndexCreationFailed(
                        createResponse.TaskUid,
                        createTask.Status,
                        RecipesSearchIndexUid,
                        SearchIndexPrimaryKeyPropertyName
                    );
                    return false;
                }
            }
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.Error_IndexCreationFailed(
                RecipesSearchIndexUid,
                SearchIndexPrimaryKeyPropertyName,
                ex
            );
            return false;
        }

        return true;
    }

    private async Task<bool> UpdateIndexFilterAttributesIfNeededAsync(CancellationToken ct)
    {
        try
        {
            MeiliFilterAttributes? filterAttributes =
                await searchClient.GetFilterableAttributesAsync(RecipesSearchIndexUid, ct);

            if (filterAttributes is null)
            {
                return false;
            }

            const string RecipeBookIdPropertyKey = "recipeBookId";
            const string RecipeDocumentKind = "kind";
            if (
                filterAttributes.Properties.IndexOf(RecipeBookIdPropertyKey) == -1
                || filterAttributes.Properties.IndexOf(RecipeDocumentKind) == -1
            )
            {
                var replaceTask = await searchClient.ReplaceFilterableAttributesAsync(
                    RecipesSearchIndexUid,
                    [RecipeBookIdPropertyKey, RecipeDocumentKind],
                    ct
                );

                TaskStatusResponse? taskOutcome = await searchClient.WaitForTaskCompletionAsync(
                    replaceTask.TaskUid,
                    ct
                );

                if (taskOutcome is null)
                {
                    logger.Error_RecipeFilterAttributesUpdateFailed(replaceTask.TaskUid);
                    return false;
                }
                if (taskOutcome.Status != MeilisearchTaskStatus.Succeeded)
                {
                    logger.Error_RecipeFilterAttributesUpdateFailed(
                        replaceTask.TaskUid,
                        taskOutcome.Status
                    );
                    return false;
                }
            }
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.Error_RecipeFilterAttributesUpdateFailed(ex);
            return false;
        }

        return true;
    }

    #endregion  Private Methods
}
