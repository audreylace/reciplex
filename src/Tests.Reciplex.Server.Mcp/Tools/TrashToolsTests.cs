using System.Text.Json;
using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using MutationResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.EmptySuccessResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using TrashedBookRecipesResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipesDomain.TrashedRecipeDao>>,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using TrashedBooksResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipeBooksDomain.TrashedRecipeBookDao>>,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using TrashedRecipeDetailResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipesDomain.TrashedRecipeDetailDao>,
    Reciplex.Server.Database.Results.NotFoundResult
>;
using TrashedRecipesResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipesDomain.TrashedRecipeDao>>,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class TrashToolsTests
{
    private static readonly Instant TrashedTime = Instant.FromUtc(2023, 12, 1, 12, 30, 15);
    private static readonly Instant PurgeAfter = Instant.FromUtc(2024, 1, 1, 0, 0);
    private const string TrashedTimeText = "2023-12-01T12:30:15Z";
    private const string PurgeAfterText = "2024-01-01T00:00:00Z";
    private static readonly string[] ReadScopes = [Scopes.TrashRead];
    private static readonly string[] RestoreScopes = [Scopes.TrashRead, Scopes.TrashRestore];
    private static readonly string[] PurgeScopes = [Scopes.TrashRead, Scopes.TrashPurge];

    [Fact]
    public async Task ListTrashedRecipesAsync_TrashRead_ReturnsMappedPage()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListTrashedRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<TrashedRecipesResult>(
                    new SuccessResult<List<TrashedRecipeDao>>([
                        CreateTrashedRecipe(id: 20, bookId: 10),
                        CreateTrashedRecipe(
                            id: 21,
                            bookId: 11,
                            name: "Salad",
                            shortDescription: "Fresh",
                            bookName: "Shared Book",
                            concurrencyTag: "v2"
                        ),
                    ])
                )
            );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedRecipes,
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal(
            [
                "bookKey",
                "bookName",
                "name",
                "purgeAfter",
                "recipeKey",
                "shortDescription",
                "trashedTime",
                "version",
            ],
            items[0].EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-20", items[0].GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", items[0].GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", items[0].GetProperty("bookName").GetString());
        Assert.Equal("Tomato Soup", items[0].GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", items[0].GetProperty("shortDescription").GetString());
        Assert.Equal(TrashedTimeText, items[0].GetProperty("trashedTime").GetString());
        Assert.Equal(PurgeAfterText, items[0].GetProperty("purgeAfter").GetString());
        Assert.Equal("v1", items[0].GetProperty("version").GetString());
        Assert.Equal("key-21", items[1].GetProperty("recipeKey").GetString());
    }

    [Fact]
    public async Task ListTrashedRecipesAsync_LimitAndCursor_ReturnsPagesAndPagingArgs()
    {
        List<TrashedRecipeDao> allRecipes =
        [
            CreateTrashedRecipe(id: 20),
            CreateTrashedRecipe(id: 21),
            CreateTrashedRecipe(id: 22),
        ];
        List<ListRecipesArgs> capturedArgs = [];
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListTrashedRecipesAsync(
                    1,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                ListRecipesArgs args = call.GetArgument<ListRecipesArgs>(1)!;
                capturedArgs.Add(args);
                long after = args.AfterRecipeId ?? 0;
                List<TrashedRecipeDao> page =
                [
                    .. allRecipes.Where(recipe => recipe.Recipe.Id > after).Take(args.ResultCount),
                ];
                return Task.FromResult<TrashedRecipesResult>(
                    new SuccessResult<List<TrashedRecipeDao>>(page)
                );
            });
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: ReadScopes,
            usersService: CreateAliceUsersService(),
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult firstResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.ListTrashedRecipes,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );
        JsonElement firstPage = GetStructured(firstResult);
        Assert.Equal(
            ["key-20", "key-21"],
            firstPage
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("recipeKey").GetString()!)
                .ToArray()
        );
        string cursor = firstPage.GetProperty("nextCursor").GetString()!;
        Assert.Equal("key-21", cursor);

        CallToolResult secondResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.ListTrashedRecipes,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor }
        );

        JsonElement secondPage = GetStructured(secondResult);
        Assert.Equal(
            ["key-22"],
            secondPage
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("recipeKey").GetString()!)
                .ToArray()
        );
        Assert.False(secondPage.TryGetProperty("nextCursor", out _));
        Assert.Equal(2, capturedArgs.Count);
        Assert.Null(capturedArgs[0].AfterRecipeId);
        Assert.Equal(21, capturedArgs[1].AfterRecipeId);
        Assert.All(capturedArgs, args => Assert.Equal(3, args.ResultCount));
        Assert.All(
            capturedArgs,
            args => Assert.Equal(RecordOrdering.ByIdIncreasing, args.ResultOrder)
        );
    }

    [Fact]
    public async Task ListTrashedBooksAsync_TrashRead_ReturnsMappedPageWithRecipeCount()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.ListTrashedRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<TrashedBooksResult>(
                    new SuccessResult<List<TrashedRecipeBookDao>>([
                        CreateTrashedBook(id: 10, recipeCount: 4),
                    ])
                )
            );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedBooks,
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal(
            [
                "bookKey",
                "name",
                "purgeAfter",
                "recipeCount",
                "shortDescription",
                "trashedTime",
                "version",
            ],
            item.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-10", item.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", item.GetProperty("name").GetString());
        Assert.Equal("Book description", item.GetProperty("shortDescription").GetString());
        Assert.Equal(TrashedTimeText, item.GetProperty("trashedTime").GetString());
        Assert.Equal(PurgeAfterText, item.GetProperty("purgeAfter").GetString());
        Assert.Equal(4, item.GetProperty("recipeCount").GetInt32());
        Assert.Equal("v1", item.GetProperty("version").GetString());
    }

    [Fact]
    public async Task ListTrashedBooksAsync_LimitAndCursor_ReturnsNextPage()
    {
        List<TrashedRecipeBookDao> allBooks = [CreateTrashedBook(id: 1), CreateTrashedBook(id: 2)];
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.ListTrashedRecipeBooksAsync(
                    1,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                ListRecipeBooksArgs args = call.GetArgument<ListRecipeBooksArgs>(1)!;
                long after = args.AfterBookKey ?? 0;
                List<TrashedRecipeBookDao> page =
                [
                    .. allBooks.Where(book => book.Book.Id > after).Take(args.ResultCount),
                ];
                return Task.FromResult<TrashedBooksResult>(
                    new SuccessResult<List<TrashedRecipeBookDao>>(page)
                );
            });

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedBooks,
            new { limit = 1 },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal("key-1", item.GetProperty("bookKey").GetString());
        Assert.Equal("key-1", structured.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task ListTrashedBookRecipesAsync_TrashedBookKey_DecodesAndMapsRecipes()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListRecipesInTrashedBookAsync(
                    1,
                    10,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<TrashedBookRecipesResult>(
                    new SuccessResult<List<TrashedRecipeDao>>([
                        CreateTrashedBookRecipe(id: 20, bookId: 10),
                        CreateTrashedBookRecipe(
                            id: 21,
                            bookId: 10,
                            name: "Salad",
                            shortDescription: "Fresh",
                            individuallyTrashed: false,
                            concurrencyTag: "v2"
                        ),
                    ])
                )
            );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedBookRecipes,
            new { bookKey = "key-10" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal(
            [
                "bookKey",
                "individuallyTrashed",
                "name",
                "purgeAfter",
                "recipeKey",
                "shortDescription",
                "version",
            ],
            items[0].EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-20", items[0].GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", items[0].GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", items[0].GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", items[0].GetProperty("shortDescription").GetString());
        Assert.True(items[0].GetProperty("individuallyTrashed").GetBoolean());
        Assert.Equal(PurgeAfterText, items[0].GetProperty("purgeAfter").GetString());
        Assert.Equal("v1", items[0].GetProperty("version").GetString());
        Assert.False(items[1].GetProperty("individuallyTrashed").GetBoolean());
    }

    [Fact]
    public async Task ListTrashedBookRecipesAsync_ServiceNotFound_ReturnsNotFound()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListRecipesInTrashedBookAsync(
                    A<long>._,
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<TrashedBookRecipesResult>(new NotFoundResult()));

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedBookRecipes,
            new { bookKey = "key-10" },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("limit", 0, "limit")]
    [InlineData("cursor", "not-a-key", "cursor")]
    [InlineData("extra", true, "extra")]
    public async Task ListTrashTool_InvalidArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue,
        string expectedField
    )
    {
        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedRecipes,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("", "validation_error", "bookKey")]
    [InlineData("not-a-key", "not_found", null)]
    public async Task ListTrashedBookRecipesAsync_InvalidBookKey_ReturnsMappedError(
        string bookKey,
        string expectedCode,
        string? expectedField
    )
    {
        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedBookRecipes,
            new { bookKey }
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task ListTrashedRecipesAsync_ServiceValidationFailure_ReturnsValidationError()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListTrashedRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<TrashedRecipesResult>(
                    new ValidationFailureResult(
                        new Dictionary<string, string[]> { ["Limit"] = ["Invalid limit."] }
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.ListTrashedRecipes,
            recipesService: recipesService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("limit", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task TrashTools_WithoutTrashRead_NotVisibleOrInvocable()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult listResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 50 }
        );
        Assert.NotEqual(true, listResult.IsError);
        Assert.DoesNotContain(
            GetStructured(listResult)
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString()),
            name =>
                name
                    is "get_trashed_recipe"
                        or "list_trashed_recipes"
                        or "list_trashed_books"
                        or "list_trashed_book_recipes"
                        or "restore_recipe"
                        or "restore_book"
                        or "permanently_delete_recipe"
                        or "permanently_delete_book"
        );

        CallToolResult invokeResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.ListTrashedRecipes,
            new Dictionary<string, object?>()
        );

        AssertError(invokeResult, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task TrashTools_WithOnlyTrashRead_ShowsReadToolsButNotRestoreOrPurgeTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: ReadScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult listResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Trash }
        );

        Assert.NotEqual(true, listResult.IsError);
        Assert.Equal(
            [
                TrashTools.ToolNames.GetTrashedRecipe,
                TrashTools.ToolNames.ListTrashedBookRecipes,
                TrashTools.ToolNames.ListTrashedBooks,
                TrashTools.ToolNames.ListTrashedRecipes,
            ],
            ItemNames(GetStructured(listResult))
        );

        CallToolResult restoreResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.RestoreRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );
        AssertError(restoreResult, McpToolException.UnknownToolCode);

        CallToolResult purgeResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );
        AssertError(purgeResult, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task TrashTools_WithTrashReadAndRestore_ShowsListAndRestoreToolsWithoutPurge()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: RestoreScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Trash }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(
            [
                TrashTools.ToolNames.GetTrashedRecipe,
                TrashTools.ToolNames.ListTrashedBookRecipes,
                TrashTools.ToolNames.ListTrashedBooks,
                TrashTools.ToolNames.ListTrashedRecipes,
                TrashTools.ToolNames.RestoreBook,
                TrashTools.ToolNames.RestoreRecipe,
            ],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task TrashTools_WithTrashReadAndPurge_ShowsListAndPermanentDeleteToolsWithoutRestore()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: PurgeScopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult listResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Trash }
        );

        Assert.NotEqual(true, listResult.IsError);
        Assert.Equal(
            [
                TrashTools.ToolNames.GetTrashedRecipe,
                TrashTools.ToolNames.ListTrashedBookRecipes,
                TrashTools.ToolNames.ListTrashedBooks,
                TrashTools.ToolNames.ListTrashedRecipes,
                TrashTools.ToolNames.PermanentlyDeleteBook,
                TrashTools.ToolNames.PermanentlyDeleteRecipe,
            ],
            ItemNames(GetStructured(listResult))
        );

        CallToolResult restoreResult = await InvokeWorkflowToolAsync(
            client,
            TrashTools.ToolNames.RestoreRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );
        AssertError(restoreResult, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_TrashRead_ReturnsMappedFullDetails()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() => recipesService.GetTrashedRecipeAsync(1, 20, A<CancellationToken>._))
            .Returns(
                Task.FromResult<TrashedRecipeDetailResult>(
                    new SuccessResult<TrashedRecipeDetailDao>(
                        new()
                        {
                            Recipe = new RecipeDao
                            {
                                Id = 20,
                                Name = "Tomato Soup",
                                ShortDescription = "Warm and comforting",
                                Details = "# Tomato Soup\n\nSimmer tomatoes.",
                                BookId = 10,
                                Created = TrashedTime,
                                LastModified = PurgeAfter,
                                ConcurrencyTag = "v1",
                                MayEdit = true,
                            },
                            BookName = "Trashed Book",
                            BookTrashed = true,
                            IndividuallyTrashed = false,
                            TrashedTime = TrashedTime,
                            PurgeAfter = PurgeAfter,
                        }
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.GetTrashedRecipe,
            new { recipeKey = "key-20" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(
            [
                "bookKey",
                "bookName",
                "bookTrashed",
                "created",
                "details",
                "individuallyTrashed",
                "lastModified",
                "name",
                "purgeAfter",
                "recipeKey",
                "shortDescription",
                "trashedTime",
                "version",
            ],
            structured.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-20", structured.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Trashed Book", structured.GetProperty("bookName").GetString());
        Assert.Equal("Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", structured.GetProperty("shortDescription").GetString());
        Assert.Equal(
            "# Tomato Soup\n\nSimmer tomatoes.",
            structured.GetProperty("details").GetString()
        );
        Assert.True(structured.GetProperty("bookTrashed").GetBoolean());
        Assert.False(structured.GetProperty("individuallyTrashed").GetBoolean());
        Assert.Equal(TrashedTimeText, structured.GetProperty("created").GetString());
        Assert.Equal(PurgeAfterText, structured.GetProperty("lastModified").GetString());
        Assert.Equal(TrashedTimeText, structured.GetProperty("trashedTime").GetString());
        Assert.Equal(PurgeAfterText, structured.GetProperty("purgeAfter").GetString());
        Assert.Equal("v1", structured.GetProperty("version").GetString());
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_ServiceNotFound_ReturnsNotFound()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.GetTrashedRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult<TrashedRecipeDetailResult>(new NotFoundResult()));

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.GetTrashedRecipe,
            new { recipeKey = "key-20" },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("", "validation_error", "recipeKey")]
    [InlineData("not-a-key", "not_found", null)]
    [InlineData("extra", "validation_error", "extra")]
    public async Task GetTrashedRecipeAsync_InvalidInput_ReturnsMappedError(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = new() { ["recipeKey"] = "key-20" };
        switch (scenario)
        {
            case "extra":
                arguments["extra"] = true;
                break;
            default:
                arguments["recipeKey"] = scenario;
                break;
        }

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            TrashTools.ToolNames.GetTrashedRecipe,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task RestoreRecipeAsync_TrashReadAndRestore_ReturnsPlainSuccess()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() => recipesService.RestoreRecipeAsync(20, 1, "v1", A<CancellationToken>._))
            .Returns(Task.FromResult<MutationResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() => recipesService.RestoreRecipeAsync(20, 1, "v1", A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreBookAsync_TrashReadAndRestore_ReturnsPlainSuccess()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.RestoreRecipeBookAsync(10, 1, "v1", A<CancellationToken>._)
            )
            .Returns(Task.FromResult<MutationResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() =>
                recipeBooksService.RestoreRecipeBookAsync(10, 1, "v1", A<CancellationToken>._)
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    public async Task RestoreRecipeAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        MutationResult result =
            failureKind == "not_found" ? new NotFoundResult() : new ForbiddenResult();
        A.CallTo(() =>
                recipesService.RestoreRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        AssertError(toolResult, expectedCode);
    }

    [Fact]
    public async Task RestoreRecipeAsync_ConflictWithCurrentTag_ReturnsVersionConflictWithCurrentVersion()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.RestoreRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<MutationResult>(new ConflictResult("v2")));

        CallToolResult result = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipe", details.GetProperty("resource").GetString());
        Assert.Equal("key-20", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task RestoreBookAsync_ConflictWithoutCurrentTag_ReturnsVersionConflict()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.RestoreRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<MutationResult>(new ConflictResult()));

        CallToolResult result = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.False(details.TryGetProperty("currentVersion", out _));
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    public async Task RestoreBookAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        MutationResult result =
            failureKind == "not_found" ? new NotFoundResult() : new ForbiddenResult();
        A.CallTo(() =>
                recipeBooksService.RestoreRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_TrashReadAndPurge_ReturnsPlainSuccess()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.PermanentlyDeleteRecipeAsync(20, 1, "v1", A<CancellationToken>._)
            )
            .Returns(Task.FromResult<MutationResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() =>
                recipesService.PermanentlyDeleteRecipeAsync(20, 1, "v1", A<CancellationToken>._)
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PermanentlyDeleteBookAsync_TrashReadAndPurge_ReturnsPlainSuccess()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    10,
                    1,
                    "v1",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<MutationResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() =>
                recipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    10,
                    1,
                    "v1",
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    public async Task PermanentlyDeleteRecipeAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        MutationResult result =
            failureKind == "not_found" ? new NotFoundResult() : new ForbiddenResult();
        A.CallTo(() =>
                recipesService.PermanentlyDeleteRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    public async Task PermanentlyDeleteBookAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        MutationResult result =
            failureKind == "not_found" ? new NotFoundResult() : new ForbiddenResult();
        A.CallTo(() =>
                recipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_ConflictWithCurrentTag_ReturnsVersionConflictWithCurrentVersion()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.PermanentlyDeleteRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<MutationResult>(new ConflictResult("v2")));

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipe", details.GetProperty("resource").GetString());
        Assert.Equal("key-20", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task PermanentlyDeleteBookAsync_ConflictWithoutCurrentTag_ReturnsVersionConflict()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<MutationResult>(new ConflictResult()));

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.False(details.TryGetProperty("currentVersion", out _));
    }

    [Theory]
    [InlineData("missing_version", "validation_error", "version")]
    [InlineData("invalid_key", "not_found", null)]
    [InlineData("extra", "validation_error", "extra")]
    public async Task PermanentlyDeleteRecipeAsync_InvalidInput_ReturnsMappedError(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = new()
        {
            ["recipeKey"] = "key-20",
            ["version"] = "v1",
        };
        switch (scenario)
        {
            case "missing_version":
                arguments["version"] = "";
                break;
            case "invalid_key":
                arguments["recipeKey"] = "not-a-key";
                break;
            case "extra":
                arguments["extra"] = true;
                break;
        }

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Theory]
    [InlineData("missing_version", "validation_error", "version")]
    [InlineData("invalid_key", "not_found", null)]
    public async Task PermanentlyDeleteBookAsync_InvalidInput_ReturnsMappedError(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["version"] = "v1",
        };
        switch (scenario)
        {
            case "missing_version":
                arguments["version"] = "";
                break;
            case "invalid_key":
                arguments["bookKey"] = "not-a-key";
                break;
        }

        CallToolResult result = await CallToolAsync(
            PurgeScopes,
            TrashTools.ToolNames.PermanentlyDeleteBook,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Theory]
    [InlineData("missing_version", "validation_error", "version")]
    [InlineData("invalid_key", "not_found", null)]
    [InlineData("extra", "validation_error", "extra")]
    public async Task RestoreRecipeAsync_InvalidInput_ReturnsMappedError(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        Dictionary<string, object?> arguments = new()
        {
            ["recipeKey"] = "key-20",
            ["version"] = "v1",
        };
        switch (scenario)
        {
            case "missing_version":
                arguments["version"] = "";
                break;
            case "invalid_key":
                arguments["recipeKey"] = "not-a-key";
                break;
            case "extra":
                arguments["extra"] = true;
                break;
        }

        CallToolResult result = await CallToolAsync(
            RestoreScopes,
            TrashTools.ToolNames.RestoreRecipe,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task Catalog_TrashCategory_ExposesListRestoreAndPermanentDeleteTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.TrashRead, Scopes.TrashRestore, Scopes.TrashPurge]
        );
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();

        string[] trashToolNames =
        [
            .. catalog
                .Entries.Where(entry => entry.Metadata.Category == McpToolCategories.Trash)
                .Select(entry => entry.Name)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(
            [
                TrashTools.ToolNames.GetTrashedRecipe,
                TrashTools.ToolNames.ListTrashedBookRecipes,
                TrashTools.ToolNames.ListTrashedBooks,
                TrashTools.ToolNames.ListTrashedRecipes,
                TrashTools.ToolNames.PermanentlyDeleteBook,
                TrashTools.ToolNames.PermanentlyDeleteRecipe,
                TrashTools.ToolNames.RestoreBook,
                TrashTools.ToolNames.RestoreRecipe,
            ],
            trashToolNames
        );
        AssertRequiredScopes(catalog, TrashTools.ToolNames.GetTrashedRecipe, Scopes.TrashRead);
        AssertRequiredScopes(
            catalog,
            TrashTools.ToolNames.PermanentlyDeleteBook,
            Scopes.TrashRead,
            Scopes.TrashPurge
        );
        AssertRequiredScopes(
            catalog,
            TrashTools.ToolNames.PermanentlyDeleteRecipe,
            Scopes.TrashRead,
            Scopes.TrashPurge
        );
    }

    private static void AssertRequiredScopes(
        McpToolCatalog catalog,
        string toolName,
        params string[] expectedScopes
    )
    {
        McpToolEntry entry = catalog.Entries.Single(entry => entry.Name == toolName);
        string[] actualScopes =
        [
            .. entry
                .Tool.Metadata.OfType<RequireMcpScopeAttribute>()
                .SelectMany(attribute => attribute.Scopes)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expectedScopes.Order(StringComparer.Ordinal).ToArray(), actualScopes);
    }

    private static TrashedRecipeDao CreateTrashedRecipe(
        long id = 20,
        long bookId = 10,
        string name = "Tomato Soup",
        string shortDescription = "Warm and comforting",
        string bookName = "Alice's Book",
        string concurrencyTag = "v1"
    ) =>
        new()
        {
            Recipe = new RecipeListEntryDao
            {
                Id = id,
                Name = name,
                ShortDescription = shortDescription,
                BookId = bookId,
                ConcurrencyTag = concurrencyTag,
            },
            BookName = bookName,
            IndividuallyTrashed = true,
            TrashedTime = TrashedTime,
            PurgeAfter = PurgeAfter,
        };

    private static TrashedRecipeBookDao CreateTrashedBook(
        long id = 10,
        string name = "Alice's Book",
        string shortDescription = "Book description",
        int recipeCount = 2,
        string concurrencyTag = "v1"
    ) =>
        new()
        {
            Book = new RecipeBookConciseDao
            {
                Id = id,
                Name = name,
                ShortDescription = shortDescription,
            },
            TrashedTime = TrashedTime,
            PurgeAfter = PurgeAfter,
            RecipeCount = recipeCount,
            ConcurrencyTag = concurrencyTag,
        };

    private static TrashedRecipeDao CreateTrashedBookRecipe(
        long id = 20,
        long bookId = 10,
        string name = "Tomato Soup",
        string shortDescription = "Warm and comforting",
        bool individuallyTrashed = true,
        string concurrencyTag = "v1"
    ) =>
        new()
        {
            Recipe = new RecipeListEntryDao
            {
                Id = id,
                Name = name,
                ShortDescription = shortDescription,
                BookId = bookId,
                ConcurrencyTag = concurrencyTag,
            },
            BookName = "Book",
            IndividuallyTrashed = individuallyTrashed,
            TrashedTime = TrashedTime,
            PurgeAfter = PurgeAfter,
        };
}
