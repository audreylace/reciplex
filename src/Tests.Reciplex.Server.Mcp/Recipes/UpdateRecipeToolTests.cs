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

public sealed class UpdateRecipeToolTests
{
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

    [Fact]
    public async Task UpdateRecipeAsync_EmptyVersion_ReturnsValidationErrorWithoutReading()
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
            UpdateRecipeTool.ToolName,
            new Dictionary<string, object?>
            {
                ["recipeKey"] = "key-20",
                ["version"] = "",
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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
    [InlineData(" ")]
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateRecipeTool.ToolName,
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
