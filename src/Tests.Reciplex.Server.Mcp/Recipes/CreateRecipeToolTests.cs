using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Recipes;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Recipes;

public sealed class CreateRecipeToolTests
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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
    [InlineData(" ")]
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateRecipeTool.ToolName,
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
}
