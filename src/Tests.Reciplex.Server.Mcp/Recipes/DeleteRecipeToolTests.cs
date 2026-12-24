using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using Reciplex.Server.Mcp.Recipes;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Recipes;

public sealed class DeleteRecipeToolTests
{
    [Fact]
    public async Task DeleteRecipeAsync_ValidInput_DeletesRecipeAndReturnsPlainSuccess()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(
            new EmptySuccessResult(),
            out Func<(long RecipeId, long UserId, string Version)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        (long RecipeId, long UserId, string Version)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(20, captured.Value.RecipeId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("v1", captured.Value.Version);
    }

    [Fact]
    public async Task DeleteRecipeAsync_EmptyVersion_ReturnsValidationErrorWithoutDeleting()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("version", details.GetProperty("field").GetString());
        Assert.Equal("Version is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    [InlineData("key--1")]
    public async Task DeleteRecipeAsync_InvalidRecipeKey_ReturnsNotFound(string recipeKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = recipeKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteRecipeAsync_MissingRecipe_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(new NotFoundResult(), out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DeleteRecipeAsync_WithoutEditPermission_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(new ForbiddenResult(), out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task DeleteRecipeAsync_ConflictWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(
            new ConflictResult("v2"),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipe", details.GetProperty("resource").GetString());
        Assert.Equal("key-20", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteRecipeAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(new ConflictResult(), out _);
        RecipeDao current = RecipeTestData.CreateRecipe(concurrencyTag: "v2");
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeDao>(current);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DeleteRecipeAsync_ConflictWithoutTagAndRecipeUnreadable_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateDeleteRecipesService(new ConflictResult(), out _);
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DeleteRecipeAsync_UnknownArgument_ReturnsValidationErrorWithoutDeleting()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteRecipeAsync_NoAccounts_ReturnsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(Scopes.BooksRead)]
    [InlineData(Scopes.BooksWrite)]
    public async Task DeleteRecipeAsync_WithoutRequiredScopes_ReturnsUnknownTool(string scope)
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [scope],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteRecipeTool.ToolName,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task DeleteRecipeAsync_GatewayDescriptor_IsDestructiveWithExpectedInputs()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await CallGatewayAsync(
            client,
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = DeleteRecipeTool.ToolName }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.False(annotations.GetProperty("idempotentHint").GetBoolean());
        JsonElement properties = descriptor.GetProperty("inputSchema").GetProperty("properties");
        Assert.True(properties.TryGetProperty("recipeKey", out _));
        Assert.True(properties.TryGetProperty("version", out _));
        Assert.True(properties.TryGetProperty("account", out _));
        string description = descriptor.GetProperty("description").GetString()!;
        Assert.DoesNotContain("queue", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("purge", description, StringComparison.OrdinalIgnoreCase);
    }

    private static IRecipesService CreateDeleteRecipesService(
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result,
        out Func<(long RecipeId, long UserId, string Version)?> getCaptured
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        (long RecipeId, long UserId, string Version)? captured = null;
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                captured = (
                    call.GetArgument<long>(0),
                    call.GetArgument<long>(1),
                    call.GetArgument<string>(2)!
                );
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipesService;
    }
}
