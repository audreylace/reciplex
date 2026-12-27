using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class RecipesToolsTests
{
    [Fact]
    public async Task CreateRecipeAsync_ValidInput_ReturnsCreatedRecipe()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateValidatingRecipesService(
            out Func<(long BookId, long UserId, CreateRecipeArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "# Tomato Soup\n\nSimmer tomatoes.",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-30", structured.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", structured.GetProperty("shortDescription").GetString());
        Assert.Equal(
            "# Tomato Soup\n\nSimmer tomatoes.",
            structured.GetProperty("details").GetString()
        );
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        Assert.Equal(RecipeTestData.CreatedText, structured.GetProperty("created").GetString());
        Assert.Equal(
            RecipeTestData.LastModifiedText,
            structured.GetProperty("lastModified").GetString()
        );
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayView").GetBoolean());
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        (long BookId, long UserId, CreateRecipeArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("Tomato Soup", captured.Value.Args.Name);
        Assert.Equal("Warm and comforting", captured.Value.Args.ShortDescription);
        Assert.Equal("# Tomato Soup\n\nSimmer tomatoes.", captured.Value.Args.Details);
    }

    [Fact]
    public async Task CreateRecipeAsync_EmptyDescriptionAndDetails_ReturnsCreatedRecipe()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateValidatingRecipesService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "",
                ["details"] = "",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("", structured.GetProperty("shortDescription").GetString());
        Assert.Equal("", structured.GetProperty("details").GetString());
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData(" ", "name")]
    [InlineData("long", "name")]
    [InlineData("long", "shortDescription")]
    [InlineData("long", "details")]
    public async Task CreateRecipeAsync_InvalidField_ReturnsValidationErrorWithoutCreating(
        string value,
        string field
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["name"] = "Tomato Soup",
            ["shortDescription"] = "Warm and comforting",
            ["details"] = "Simmer tomatoes.",
        };
        arguments[field] =
            value == "long"
                ? new string(
                    'a',
                    field switch
                    {
                        "name" => RecipeDbObject.NameMaxLength + 1,
                        "shortDescription" => RecipeDbObject.ShortDescriptionMaxLength + 1,
                        _ => RecipeDbObject.DetailsMaxLength + 1,
                    }
                )
                : value;

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(field, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateRecipeAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult
        > invalid = new ValidationFailureResult(
            new Dictionary<string, string[]> { ["Name"] = ["Recipe name is required."] }
        );
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("name", details.GetProperty("field").GetString());
        Assert.Equal("Recipe name is required.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task CreateRecipeAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateRecipesService(new NotFoundResult());
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task CreateRecipeAsync_ReadOnlyBook_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = CreateRecipesService(new ForbiddenResult());
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData("key--1")]
    public async Task CreateRecipeAsync_InvalidBookKey_ReturnsNotFoundWithoutCreating(
        string bookKey
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task CreateRecipeAsync_MissingBookKey_ReturnsValidationError(string? bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateRecipeAsync_ExplicitAccount_CreatesForThatAccount()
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
        IRecipesService recipesService = CreateValidatingRecipesService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
                ["account"] = "key-2",
            }
        );

        Assert.NotEqual(true, result.IsError);
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    10,
                    2,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateRecipeAsync_UnknownArgument_ReturnsValidationErrorWithoutCreating()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(Scopes.BooksRead)]
    [InlineData(Scopes.BooksWrite)]
    public async Task CreateRecipeAsync_WithoutRequiredScopes_ReturnsUnknownTool(string scope)
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [scope],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.CreateRecipe,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["name"] = "Tomato Soup",
                ["shortDescription"] = "Warm and comforting",
                ["details"] = "Simmer tomatoes.",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipesService CreateValidatingRecipesService(
        out Func<(long BookId, long UserId, CreateRecipeArgs Args)?> getCaptured
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        (long BookId, long UserId, CreateRecipeArgs Args)? captured = null;
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                long bookId = call.GetArgument<long>(0);
                long userId = call.GetArgument<long>(1);
                CreateRecipeArgs args =
                    call.GetArgument<CreateRecipeArgs>(2)
                    ?? throw new InvalidOperationException("Expected create recipe arguments.");
                captured = (bookId, userId, args);
                ValidationResult validation = new CreateRecipeArgsValidator().Validate(args);
                DatabaseResultVariant<
                    SuccessResult<RecipeDao>,
                    ForbiddenResult,
                    NotFoundResult,
                    ValidationFailureResult
                > result = validation.IsValid
                    ? new SuccessResult<RecipeDao>(
                        RecipeTestData.CreateRecipe(
                            id: 30,
                            bookId: bookId,
                            name: args.Name,
                            shortDescription: args.ShortDescription,
                            details: args.Details
                        )
                    )
                    : new ValidationFailureResult(validation.ToDictionary());
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipesService;
    }

    private static IRecipesService CreateRecipesService(
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult
        > result
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));
        return recipesService;
    }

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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task DeleteRecipeAsync_MissingVersion_ReturnsValidationErrorWithoutDeleting(
        string? version
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = version }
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task DeleteRecipeAsync_MissingRecipeKey_ReturnsValidationError(string? recipeKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = recipeKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipeKey", details.GetProperty("field").GetString());
        Assert.Equal("Recipe key is required.", details.GetProperty("message").GetString());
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.DeleteRecipe,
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
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = RecipesTools.ToolNames.DeleteRecipe }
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = recipeKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task GetRecipeAsync_MissingRecipeKey_ReturnsValidationError(string? recipeKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = recipeKey }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipeKey", details.GetProperty("field").GetString());
        Assert.Equal("Recipe key is required.", details.GetProperty("message").GetString());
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.GetRecipe,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.ListRecipes,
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

    [Fact]
    public async Task UpdateRecipeAsync_NameOnly_PreservesOmittedFields()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = CreateValidatingRecipesService(
            current,
            out Func<(
                long RecipeId,
                long UserId,
                string Version,
                UpdateRecipeArgs Args
            )?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-20", structured.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Roasted Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", structured.GetProperty("shortDescription").GetString());
        Assert.Equal(
            "# Tomato Soup\n\nSimmer tomatoes.",
            structured.GetProperty("details").GetString()
        );
        Assert.Equal("v2", structured.GetProperty("version").GetString());
        Assert.Equal(RecipeTestData.CreatedText, structured.GetProperty("created").GetString());
        Assert.Equal(
            RecipeTestData.LastModifiedText,
            structured.GetProperty("lastModified").GetString()
        );
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayView").GetBoolean());
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        (long RecipeId, long UserId, string Version, UpdateRecipeArgs Args)? captured =
            getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(20, captured.Value.RecipeId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("v1", captured.Value.Version);
        Assert.Equal("Roasted Tomato Soup", captured.Value.Args.Name);
        Assert.Equal("Warm and comforting", captured.Value.Args.ShortDescription);
        Assert.Equal("# Tomato Soup\n\nSimmer tomatoes.", captured.Value.Args.Details);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateRecipeAsync_DetailsOnly_PreservesOmittedFields()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = CreateValidatingRecipesService(
            current,
            out Func<(
                long RecipeId,
                long UserId,
                string Version,
                UpdateRecipeArgs Args
            )?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["details"] = "# Updated\n\nServe warm.",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", structured.GetProperty("shortDescription").GetString());
        Assert.Equal("# Updated\n\nServe warm.", structured.GetProperty("details").GetString());
        (long RecipeId, long UserId, string Version, UpdateRecipeArgs Args)? captured =
            getCaptured();
        Assert.NotNull(captured);
        Assert.Equal("Tomato Soup", captured.Value.Args.Name);
        Assert.Equal("Warm and comforting", captured.Value.Args.ShortDescription);
        Assert.Equal("# Updated\n\nServe warm.", captured.Value.Args.Details);
    }

    [Fact]
    public async Task UpdateRecipeAsync_EmptyShortDescription_UpdatesToEmpty()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = CreateValidatingRecipesService(current, out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["shortDescription"] = "",
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("", GetStructured(result).GetProperty("shortDescription").GetString());
    }

    [Fact]
    public async Task UpdateRecipeAsync_NoMutableFields_ReturnsValidationErrorWithoutReading()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?> { ["recipeKey"] = "key-20", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(
            "At least one of name, shortDescription, or details is required.",
            GetErrorDetails(result).GetProperty("message").GetString()
        );
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("name", "Name must not be null.")]
    [InlineData("shortDescription", "Short description must not be null.")]
    [InlineData("details", "Details must not be null.")]
    public async Task UpdateRecipeAsync_ExplicitNullField_ReturnsValidationError(
        string field,
        string expectedMessage
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                [field] = null,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(field, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task UpdateRecipeAsync_MissingVersion_ReturnsValidationErrorWithoutReading(
        string? version
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = version,
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("version", GetErrorDetails(result).GetProperty("field").GetString());
        Assert.Equal(
            "Version is required.",
            GetErrorDetails(result).GetProperty("message").GetString()
        );
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData(" ", "name")]
    [InlineData("long", "name")]
    [InlineData("long", "shortDescription")]
    [InlineData("long", "details")]
    public async Task UpdateRecipeAsync_InvalidField_ReturnsValidationErrorWithoutUpdating(
        string value,
        string field
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = CreateValidatingRecipesService(current, out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");
        Dictionary<string, object?> arguments = new()
        {
            ["recipeKey"] = "key-20",
            ["version"] = "v1",
        };
        arguments[field] =
            value == "long"
                ? new string(
                    'a',
                    field switch
                    {
                        "name" => RecipeDbObject.NameMaxLength + 1,
                        "shortDescription" => RecipeDbObject.ShortDescriptionMaxLength + 1,
                        _ => RecipeDbObject.DetailsMaxLength + 1,
                    }
                )
                : value;

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(field, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateRecipeAsync_MissingRecipe_ReturnsNotFoundWithoutUpdating()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData("key--1")]
    public async Task UpdateRecipeAsync_InvalidRecipeKey_ReturnsNotFoundWithoutReading(
        string recipeKey
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = recipeKey,
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task UpdateRecipeAsync_MissingRecipeKey_ReturnsValidationError(string? recipeKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = recipeKey,
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipeKey", details.GetProperty("field").GetString());
        Assert.Equal("Recipe key is required.", details.GetProperty("message").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateRecipeAsync_ReadOnlyRecipe_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe(mayEdit: false);
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeDao>(current);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > forbidden = new ForbiddenResult();
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    20,
                    1,
                    "v1",
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(forbidden));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task UpdateRecipeAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeDao>(current);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > invalid = new ValidationFailureResult(
            new Dictionary<string, string[]> { ["Details"] = ["Details are invalid."] }
        );
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    20,
                    1,
                    "v1",
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("details", details.GetProperty("field").GetString());
        Assert.Equal("Details are invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UpdateRecipeAsync_ConflictWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao current = RecipeTestData.CreateRecipe();
        IRecipesService recipesService = CreateConflictRecipesService(
            current,
            new ConflictResult("v2")
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipe", details.GetProperty("resource").GetString());
        Assert.Equal("key-20", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateRecipeAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao firstRead = RecipeTestData.CreateRecipe(concurrencyTag: "v1");
        RecipeDao secondRead = RecipeTestData.CreateRecipe(concurrencyTag: "v2");
        IRecipesService recipesService = CreateConflictRecipesServiceWithReads(
            firstRead,
            new SuccessResult<RecipeDao>(secondRead),
            new ConflictResult()
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task UpdateRecipeAsync_ConflictWithoutTagAndRecipeUnreadable_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeDao firstRead = RecipeTestData.CreateRecipe(concurrencyTag: "v1");
        IRecipesService recipesService = CreateConflictRecipesServiceWithReads(
            firstRead,
            new NotFoundResult(),
            new ConflictResult()
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task UpdateRecipeAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipesService: recipesService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateRecipeAsync_NoAccounts_ReturnsAccountRequiredWithoutReading()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(Scopes.BooksRead)]
    [InlineData(Scopes.BooksWrite)]
    public async Task UpdateRecipeAsync_WithoutRequiredScopes_ReturnsUnknownTool(string scope)
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [scope],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            RecipesTools.ToolNames.UpdateRecipe,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "v1",
                ["name"] = "Roasted Tomato Soup",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipesService CreateValidatingRecipesService(
        RecipeDao current,
        out Func<(long RecipeId, long UserId, string Version, UpdateRecipeArgs Args)?> getCaptured
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        (long RecipeId, long UserId, string Version, UpdateRecipeArgs Args)? captured = null;
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeDao>(current);
        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                long recipeId = call.GetArgument<long>(0);
                long userId = call.GetArgument<long>(1);
                string version = call.GetArgument<string>(2)!;
                UpdateRecipeArgs args =
                    call.GetArgument<UpdateRecipeArgs>(3)
                    ?? throw new InvalidOperationException("Expected update recipe arguments.");
                captured = (recipeId, userId, version, args);
                ValidationResult validation = new UpdateRecipeArgsValidator().Validate(args);
                DatabaseResultVariant<
                    SuccessResult<RecipeDao>,
                    ForbiddenResult,
                    NotFoundResult,
                    ValidationFailureResult,
                    ConflictResult
                > result = validation.IsValid
                    ? new SuccessResult<RecipeDao>(
                        RecipeTestData.CreateRecipe(
                            id: current.Id,
                            bookId: current.BookId,
                            name: args.Name,
                            shortDescription: args.ShortDescription,
                            details: args.Details,
                            concurrencyTag: "v2",
                            mayEdit: current.MayEdit,
                            created: current.Created
                        )
                    )
                    : new ValidationFailureResult(validation.ToDictionary());
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipesService;
    }

    private static IRecipesService CreateConflictRecipesService(
        RecipeDao current,
        ConflictResult conflict
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeDao>(current);
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflictResult = conflict;
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    20,
                    1,
                    "v1",
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflictResult));
        return recipesService;
    }

    private static IRecipesService CreateConflictRecipesServiceWithReads(
        RecipeDao firstRead,
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> fallbackRead,
        ConflictResult conflict
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        int readCount = 0;
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .ReturnsLazily(_ =>
            {
                readCount++;
                DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> result =
                    readCount == 1 ? new SuccessResult<RecipeDao>(firstRead) : fallbackRead;
                return Task.FromResult(result);
            });
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflictResult = conflict;
        A.CallTo(() =>
                recipesService.UpdateRecipeAsync(
                    20,
                    1,
                    "v1",
                    A<UpdateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflictResult));
        return recipesService;
    }
}
