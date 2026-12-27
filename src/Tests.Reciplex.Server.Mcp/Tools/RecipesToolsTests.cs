using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using static Tests.Reciplex.Server.Mcp.Tools.RecipeTestData;
using RecipeCreateResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipesDomain.RecipeDao>,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using RecipeDeleteResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.EmptySuccessResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using RecipeGetResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipesDomain.RecipeDao>,
    Reciplex.Server.Database.Results.NotFoundResult
>;
using RecipeListResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipesDomain.RecipeListEntryDao>>,
    Reciplex.Server.Database.Results.NotFoundResult
>;
using RecipeUpdateResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipesDomain.RecipeDao>,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult,
    Reciplex.Server.Database.Results.ConflictResult
>;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class RecipesToolsTests
{
    private static readonly string[] ReadScopes = [Scopes.BooksRead];
    private static readonly string[] WriteScopes = [Scopes.BooksRead, Scopes.BooksWrite];

    [Fact]
    public async Task ListRecipesAsync_ViewableRecipes_ReturnsMappedPageAndArgs()
    {
        List<RecipeListEntryDao> entries =
        [
            CreateEntry(id: 20, bookId: 10, name: "Tomato Soup", concurrencyTag: "rv1"),
            CreateEntry(id: 21, bookId: 11, name: "Salad", concurrencyTag: "rv2"),
        ];
        IRecipesService recipesService = A.Fake<IRecipesService>();
        (long UserId, ListRecipesArgs Args)? captured = null;
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                captured = (call.GetArgument<long>(0), call.GetArgument<ListRecipesArgs>(1)!);
                return Task.FromResult<RecipeListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeListEntryDao>>(entries)
                );
            });

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.ListRecipes,
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal(
            ["bookKey", "name", "recipeKey", "shortDescription", "version"],
            items[0].EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.Equal("key-20", items[0].GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", items[0].GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", items[0].GetProperty("name").GetString());
        Assert.Equal("Warm and comforting", items[0].GetProperty("shortDescription").GetString());
        Assert.Equal("rv1", items[0].GetProperty("version").GetString());
        Assert.Equal("key-21", items[1].GetProperty("recipeKey").GetString());
        Assert.NotNull(captured);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Null(captured.Value.Args.AfterRecipeId);
        Assert.Null(captured.Value.Args.RecipeBookId);
        Assert.Equal(RecordOrdering.ByIdIncreasing, captured.Value.Args.ResultOrder);
        Assert.Equal(26, captured.Value.Args.ResultCount);
    }

    [Fact]
    public async Task ListRecipesAsync_WithLimit_ReturnsFirstPageAndNextCursor()
    {
        IRecipesService recipesService = CreateListRecipesService([
            CreateEntry(id: 20),
            CreateEntry(id: 21),
            CreateEntry(id: 22),
        ]);

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.ListRecipes,
            new { limit = 2 },
            recipesService: recipesService
        );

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
        IRecipesService recipesService = CreateListRecipesService([CreateEntry()]);

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.ListRecipes,
            new
            {
                bookKey = "key-10",
                cursor = "key-15",
                limit = 5,
            },
            recipesService: recipesService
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

    [Theory]
    [InlineData("bookKey", "not-a-key", "not_found", null)]
    [InlineData("bookKey", " ", "not_found", null)]
    [InlineData("limit", 0, "validation_error", "limit")]
    [InlineData("limit", 101, "validation_error", "limit")]
    [InlineData("cursor", " ", "validation_error", "cursor")]
    [InlineData("cursor", "not-a-key", "validation_error", "cursor")]
    public async Task ListRecipesAsync_InvalidInput_ReturnsErrorWithoutListing(
        string argumentName,
        object argumentValue,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.ListRecipes,
            new Dictionary<string, object?> { [argumentName] = argumentValue },
            recipesService: recipesService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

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
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetRecipeAsync_AccessibleRecipe_ReturnsRecipeWithPermissions(bool mayEdit)
    {
        IRecipesService recipesService = CreateGetRecipeService(CreateRecipe(mayEdit: mayEdit));

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.GetRecipe,
            new { recipeKey = "key-20" },
            recipesService: recipesService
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
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:13:20Z", structured.GetProperty("created").GetString());
        Assert.Equal("2023-11-14T22:15:00Z", structured.GetProperty("lastModified").GetString());
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayView").GetBoolean());
        Assert.Equal(mayEdit, permissions.GetProperty("mayEdit").GetBoolean());
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetRecipeAsync_UnknownArgument_ReturnsValidationError()
    {
        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.GetRecipe,
            new { recipeKey = "key-20", extra = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("Warm and comforting", "# Tomato Soup\n\nSimmer tomatoes.")]
    [InlineData("", "")]
    public async Task CreateRecipeAsync_ValidInput_ReturnsCreatedRecipeAndSendsArgs(
        string shortDescription,
        string details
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
                captured = (
                    call.GetArgument<long>(0),
                    call.GetArgument<long>(1),
                    call.GetArgument<CreateRecipeArgs>(2)!
                );
                return Task.FromResult<RecipeCreateResult>(
                    new SuccessResult<RecipeDao>(
                        CreateRecipe(
                            name: captured.Value.Args.Name,
                            shortDescription: captured.Value.Args.ShortDescription,
                            details: captured.Value.Args.Details
                        )
                    )
                );
            });

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.CreateRecipe,
            new
            {
                bookKey = "key-10",
                name = "Tomato Soup",
                shortDescription,
                details,
            },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-20", structured.GetProperty("recipeKey").GetString());
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Tomato Soup", structured.GetProperty("name").GetString());
        Assert.Equal(shortDescription, structured.GetProperty("shortDescription").GetString());
        Assert.Equal(details, structured.GetProperty("details").GetString());
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("Tomato Soup", captured.Value.Args.Name);
        Assert.Equal(shortDescription, captured.Value.Args.ShortDescription);
        Assert.Equal(details, captured.Value.Args.Details);
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData("long", "name")]
    [InlineData("long", "shortDescription")]
    [InlineData("long", "details")]
    public async Task CreateRecipeAsync_InvalidField_ReturnsValidationWithoutCreating(
        string value,
        string field
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["name"] = "Tomato Soup",
            ["shortDescription"] = "Warm and comforting",
            ["details"] = "# Tomato Soup",
        };
        arguments[field] =
            value == "long"
                ? (
                    field switch
                    {
                        "name" => new string('a', 129),
                        "shortDescription" => new string('a', 257),
                        _ => new string('a', 1_048_577),
                    }
                )
                : value;

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.CreateRecipe,
            arguments,
            recipesService: recipesService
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

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    [InlineData("validation", McpToolException.ValidationErrorCode)]
    public async Task CreateRecipeAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        RecipeCreateResult result = failureKind switch
        {
            "not_found" => new NotFoundResult(),
            "forbidden" => new ForbiddenResult(),
            "validation" => new ValidationFailureResult(
                new Dictionary<string, string[]> { ["Name"] = ["Recipe name is invalid."] }
            ),
            _ => throw new InvalidOperationException(),
        };
        A.CallTo(() =>
                recipesService.CreateRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CreateRecipeArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.CreateRecipe,
            new
            {
                bookKey = "key-10",
                name = "Tomato Soup",
                shortDescription = "Warm and comforting",
                details = "# Tomato Soup",
            },
            recipesService: recipesService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData(
        true,
        "Renamed",
        false,
        null,
        false,
        null,
        "Renamed",
        "Warm and comforting",
        "# Tomato Soup\n\nSimmer tomatoes."
    )]
    [InlineData(
        false,
        null,
        true,
        "Updated",
        false,
        null,
        "Tomato Soup",
        "Updated",
        "# Tomato Soup\n\nSimmer tomatoes."
    )]
    [InlineData(
        false,
        null,
        false,
        null,
        true,
        "# New",
        "Tomato Soup",
        "Warm and comforting",
        "# New"
    )]
    [InlineData(true, "Renamed", true, "", true, "", "Renamed", "", "")]
    public async Task UpdateRecipeAsync_SuppliedFieldsMerged_PreservesOmittedFields(
        bool includeName,
        string? name,
        bool includeShortDescription,
        string? shortDescription,
        bool includeDetails,
        string? details,
        string expectedName,
        string expectedShortDescription,
        string expectedDetails
    )
    {
        IRecipesService recipesService = CreateUpdateRecipeService(
            CreateRecipe(),
            out Func<UpdateRecipeArgs?> getCaptured
        );
        Dictionary<string, object?> arguments = new()
        {
            ["recipeKey"] = "key-20",
            ["version"] = "v1",
        };
        if (includeName)
        {
            arguments["name"] = name;
        }

        if (includeShortDescription)
        {
            arguments["shortDescription"] = shortDescription;
        }

        if (includeDetails)
        {
            arguments["details"] = details;
        }

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            arguments,
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(expectedName, GetStructured(result).GetProperty("name").GetString());
        UpdateRecipeArgs? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(expectedName, captured.Name);
        Assert.Equal(expectedShortDescription, captured.ShortDescription);
        Assert.Equal(expectedDetails, captured.Details);
    }

    [Theory]
    [InlineData("no_fields", null, "validation_error", null)]
    [InlineData("name", null, "validation_error", "name")]
    [InlineData("shortDescription", null, "validation_error", "shortDescription")]
    [InlineData("details", null, "validation_error", "details")]
    [InlineData("name", "missing_version", "validation_error", "version")]
    [InlineData("name", "invalid_key", "not_found", null)]
    public async Task UpdateRecipeAsync_InvalidInput_ReturnsErrorBeforeReading(
        string field,
        string? scenario,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        Dictionary<string, object?> arguments = new()
        {
            ["recipeKey"] = "key-20",
            ["version"] = "v1",
        };
        if (scenario != "no_fields")
        {
            arguments[field] = null;
            if (scenario == "missing_version")
            {
                arguments["version"] = "";
                arguments[field] = "Renamed";
            }
            else if (scenario == "invalid_key")
            {
                arguments["recipeKey"] = "not-a-key";
                arguments[field] = "Renamed";
            }
        }

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            arguments,
            recipesService: recipesService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() => recipesService.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateRecipeAsync_ReadOnlyRecipe_ReturnsForbidden()
    {
        IRecipesService recipesService = CreateUpdateRecipeService(
            CreateRecipe(),
            out _,
            respond: (_, _) => new ForbiddenResult()
        );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            new
            {
                recipeKey = "key-20",
                version = "v1",
                name = "Renamed",
            },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task UpdateRecipeAsync_MissingRecipe_ReturnsNotFound()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() => recipesService.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<RecipeGetResult>(new NotFoundResult()));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            new
            {
                recipeKey = "key-20",
                version = "v1",
                name = "Renamed",
            },
            recipesService: recipesService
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

    [Fact]
    public async Task UpdateRecipeAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IRecipesService recipesService = CreateUpdateRecipeService(
            CreateRecipe(),
            out _,
            respond: (_, _) => new ConflictResult("v2")
        );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            new
            {
                recipeKey = "key-20",
                version = "v1",
                name = "Renamed",
            },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("recipe", details.GetProperty("resource").GetString());
        Assert.Equal("key-20", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task DeleteRecipeAsync_ValidInput_DeletesRecipeAndReturnsPlainSuccess()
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
                return Task.FromResult<RecipeDeleteResult>(new EmptySuccessResult());
            });

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.DeleteRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal((20L, 1L, "v1"), captured);
    }

    [Theory]
    [InlineData(null, "v1", "recipeKey", "Recipe key is required.")]
    [InlineData(" ", "v1", "recipeKey", "Recipe key is required.")]
    [InlineData("key-20", null, "version", "Version is required.")]
    [InlineData("key-20", "", "version", "Version is required.")]
    public async Task DeleteRecipeAsync_InvalidInput_ReturnsValidationWithoutDeleting(
        string? recipeKey,
        string? version,
        string expectedField,
        string expectedMessage
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.DeleteRecipe,
            new { recipeKey, version },
            recipesService: recipesService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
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
    [InlineData("key-20", "v1", McpToolException.NotFoundCode)]
    [InlineData("key-20", "v1", McpToolException.ForbiddenCode)]
    [InlineData("key-20", "v1", McpToolException.VersionConflictCode)]
    public async Task DeleteRecipeAsync_ServiceFailure_ReturnsMappedError(
        string recipeKey,
        string version,
        string expectedCode
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        RecipeDeleteResult result =
            expectedCode == McpToolException.ForbiddenCode ? new ForbiddenResult()
            : expectedCode == McpToolException.VersionConflictCode ? new ConflictResult("v2")
            : new NotFoundResult();
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.DeleteRecipe,
            new { recipeKey, version },
            recipesService: recipesService
        );

        AssertError(toolResult, expectedCode);
    }

    private static IRecipesService CreateGetRecipeService(RecipeDao recipe)
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() => recipesService.GetRecipeAsync(recipe.Id, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<RecipeGetResult>(new SuccessResult<RecipeDao>(recipe)));
        return recipesService;
    }

    private static IRecipesService CreateListRecipesService(List<RecipeListEntryDao> entries)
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
                Task.FromResult<RecipeListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeListEntryDao>>(entries)
                )
            );
        return recipesService;
    }

    private static IRecipesService CreateUpdateRecipeService(
        RecipeDao current,
        out Func<UpdateRecipeArgs?> getCaptured,
        Func<RecipeDao, UpdateRecipeArgs, RecipeUpdateResult>? respond = null
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        UpdateRecipeArgs? captured = null;
        A.CallTo(() => recipesService.GetRecipeAsync(current.Id, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<RecipeGetResult>(new SuccessResult<RecipeDao>(current)));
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
                captured = call.GetArgument<UpdateRecipeArgs>(3);
                RecipeUpdateResult result = respond is not null
                    ? respond(current, captured!)
                    : new SuccessResult<RecipeDao>(
                        CreateRecipe(
                            id: current.Id,
                            bookId: current.BookId,
                            name: captured!.Name,
                            shortDescription: captured.ShortDescription,
                            details: captured.Details,
                            concurrencyTag: "v2",
                            mayEdit: current.MayEdit
                        )
                    );
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipesService;
    }
}
