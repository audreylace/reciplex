using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Recipes;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Recipes;

public sealed class ListRecipesToolTests
{
    [Fact]
    public async Task ListRecipesAsync_ViewableRecipes_ReturnsPageWithVersionsAndBookKeys()
    {
        IUsersService usersService = CreateAliceUsersService();
        List<RecipeListEntryDao> entries =
        [
            RecipeTestData.CreateEntry(
                id: 20,
                bookId: 10,
                name: "Tomato Soup",
                concurrencyTag: "rv1"
            ),
            RecipeTestData.CreateEntry(id: 21, bookId: 11, name: "Salad", concurrencyTag: "rv2"),
            RecipeTestData.CreateEntry(id: 22, bookId: 10, name: "Bread", concurrencyTag: "rv3"),
        ];
        IRecipesService recipesService = CreateRecipesService(entries);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(3, items.Length);
        Assert.Equal(
            ["bookKey", "name", "recipeKey", "shortDescription", "version"],
            items[0].EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-20", items[0].GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", items[0].GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", items[0].GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", items[0].GetProperty("shortDescription").GetString());
        Assert.Equal("rv1", items[0].GetProperty("version").GetString());
        Assert.Equal("key-11", items[1].GetProperty("bookKey").GetString());
        Assert.Equal("rv2", items[1].GetProperty("version").GetString());
        Assert.Equal("key-22", items[2].GetProperty("recipeKey").GetString());
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    1,
                    A<ListRecipesArgs>.That.Matches(args =>
                        args.AfterRecipeId == null
                        && args.RecipeBookId == null
                        && args.ResultOrder == RecordOrdering.ByIdIncreasing
                        && args.ResultCount == 26
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ListRecipesAsync_WithLimit_ReturnsFirstPageAndNextCursor()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateRecipesService([
            RecipeTestData.CreateEntry(id: 20),
            RecipeTestData.CreateEntry(id: 21),
            RecipeTestData.CreateEntry(id: 22),
        ]);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(
            ["key-20", "key-21"],
            structured
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("recipeKey").GetString()!)
                .ToArray()
        );
        Assert.Equal("key-21", structured.GetProperty("nextCursor").GetString());
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    1,
                    A<ListRecipesArgs>.That.Matches(args => args.ResultCount == 3),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ListRecipesAsync_WithBookKeyAndCursor_PassesFiltersToDomain()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateRecipesService([
            RecipeTestData.CreateEntry(id: 20, bookId: 10),
        ]);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["cursor"] = "key-15",
                ["limit"] = 5,
            }
        );

        Assert.NotEqual(true, result.IsError);
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    1,
                    A<ListRecipesArgs>.That.Matches(args =>
                        args.AfterRecipeId == 15 && args.RecipeBookId == 10 && args.ResultCount == 6
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ListRecipesAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<List<RecipeListEntryDao>>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    [InlineData("key--1")]
    public async Task ListRecipesAsync_InvalidBookKey_ReturnsNotFoundWithoutListing(string bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("limit", 0)]
    [InlineData("limit", 101)]
    [InlineData("cursor", " ")]
    [InlineData("cursor", "not-a-key")]
    public async Task ListRecipesAsync_InvalidPagingArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(argumentName, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListRecipesAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?> { ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task ListRecipesAsync_NoAccounts_ReturnsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListRecipesAsync_WithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListRecipesTool.ToolName,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipesService CreateRecipesService(List<RecipeListEntryDao> entries)
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<
                    DatabaseResultVariant<SuccessResult<List<RecipeListEntryDao>>, NotFoundResult>
                >(new SuccessResult<List<RecipeListEntryDao>>(entries))
            );
        return recipesService;
    }
}
