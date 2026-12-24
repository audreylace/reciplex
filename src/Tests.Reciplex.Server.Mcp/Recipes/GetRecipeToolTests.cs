using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Recipes;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Recipes;

public sealed class GetRecipeToolTests
{
    [Fact]
    public async Task GetRecipeAsync_AccessibleRecipe_ReturnsRecipeWithPermissions()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao recipe = RecipeTestData.CreateRecipe(
            id: 20,
            bookId: 10,
            name: "Tomato Soup",
            shortDescription: "Warm and comforting",
            details: "# Tomato Soup\n\nSimmer tomatoes.",
            concurrencyTag: "rv1"
        );
        IRecipesService recipesService = CreateRecipesService(recipe);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-20", structured.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", structured.GetProperty("shortDescription").GetString());
        Assert.Equal(
            "# Tomato Soup\n\nSimmer tomatoes.",
            structured.GetProperty("details").GetString()
        );
        Assert.Equal("rv1", structured.GetProperty("version").GetString());
        Assert.Equal(RecipeTestData.CreatedText, structured.GetProperty("created").GetString());
        Assert.Equal(
            RecipeTestData.LastModifiedText,
            structured.GetProperty("lastModified").GetString()
        );
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayView").GetBoolean());
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        Assert.Equal(
            [
                "bookKey",
                "created",
                "details",
                "lastModified",
                "name",
                "permissions",
                "recipeKey",
                "shortDescription",
                "version",
            ],
            structured.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetRecipeAsync_ReadOnlyRecipe_ReturnsMayEditFalse()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateRecipesService(
            RecipeTestData.CreateRecipe(mayEdit: false)
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement permissions = GetStructured(result).GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayView").GetBoolean());
        Assert.False(permissions.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task GetRecipeAsync_MissingRecipe_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    [InlineData("key--1")]
    public async Task GetRecipeAsync_InvalidRecipeKey_ReturnsNotFoundWithoutReading(
        string recipeKey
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
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = recipeKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetRecipeAsync_ExplicitAccount_UsesThatAccount()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult, ForbiddenResult> allowed =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 2,
                    DisplayName = "Alice Work",
                    ConcurrencyTag = "v2",
                }
            );
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 2, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(allowed));
        IRecipesService recipesService = CreateRecipesService(RecipeTestData.CreateRecipe());
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["account"] = "key-2" }
        );

        Assert.NotEqual(true, result.IsError);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 2, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetRecipeAsync_UnknownArgument_ReturnsValidationError()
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
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task GetRecipeAsync_WithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipesService CreateRecipesService(RecipeDao recipe)
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> result =
            new SuccessResult<RecipeDao>(recipe);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        return recipesService;
    }
}
