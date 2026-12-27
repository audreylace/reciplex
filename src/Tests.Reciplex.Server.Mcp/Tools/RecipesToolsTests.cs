using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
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
    public async Task ListRecipesAsync_ViewableRecipes_ReturnsMappedPage()
    {
        List<RecipeListEntryDao> entries =
        [
            CreateEntry(id: 20, bookId: 10, name: "Tomato Soup", concurrencyTag: "rv1"),
            CreateEntry(id: 21, bookId: 11, name: "Salad", concurrencyTag: "rv2"),
        ];
        IRecipesService recipesService = CreateListRecipesService(entries);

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
    }

    [Fact]
    public async Task ListRecipesAsync_WithLimitAndCursor_ReturnsPages()
    {
        List<RecipeListEntryDao> allEntries =
        [
            CreateEntry(id: 20),
            CreateEntry(id: 21),
            CreateEntry(id: 22),
        ];
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                ListRecipesArgs args = call.GetArgument<ListRecipesArgs>(1)!;
                long after = args.AfterRecipeId ?? 0;
                List<RecipeListEntryDao> page =
                [
                    .. allEntries.Where(entry => entry.Id > after).Take(args.ResultCount),
                ];
                return Task.FromResult<RecipeListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeListEntryDao>>(page)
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
            RecipesTools.ToolNames.ListRecipes,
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
            RecipesTools.ToolNames.ListRecipes,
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
    }

    [Fact]
    public async Task ListRecipesAsync_WithBookKeyAndCursor_ReturnsFilteredItems()
    {
        List<RecipeListEntryDao> allEntries =
        [
            CreateEntry(id: 20, bookId: 10),
            CreateEntry(id: 21, bookId: 10),
            CreateEntry(id: 22, bookId: 11),
        ];
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.ListRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                ListRecipesArgs args = call.GetArgument<ListRecipesArgs>(1)!;
                long after = args.AfterRecipeId ?? 0;
                List<RecipeListEntryDao> page =
                [
                    .. allEntries
                        .Where(entry =>
                            (args.RecipeBookId is null || entry.BookId == args.RecipeBookId)
                            && entry.Id > after
                        )
                        .Take(args.ResultCount),
                ];
                return Task.FromResult<RecipeListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeListEntryDao>>(page)
                );
            });

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.ListRecipes,
            new
            {
                bookKey = "key-10",
                cursor = "key-20",
                limit = 5,
            },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal(
            ["key-21"],
            structured
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("recipeKey").GetString()!)
                .ToArray()
        );
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetRecipeAsync_AccessibleRecipe_ReturnsRecipeWithPermissions(bool mayEdit)
    {
        IRecipesService recipesService = CreateGetRecipeService(CreateRecipe(mayEdit: mayEdit));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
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
        Assert.Equal(mayEdit, structured.GetProperty("mayEdit").GetBoolean());
        Assert.False(structured.TryGetProperty("created", out _));
        Assert.False(structured.TryGetProperty("lastModified", out _));
    }

    [Fact]
    public async Task GetRecipeAsync_ReadOnlyScope_ReturnsMayEditFalse()
    {
        IRecipesService recipesService = CreateGetRecipeService(CreateRecipe(mayEdit: true));

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            RecipesTools.ToolNames.GetRecipe,
            new { recipeKey = "key-20" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.False(GetStructured(result).GetProperty("mayEdit").GetBoolean());
    }

    [Theory]
    [InlineData("Warm and comforting", "# Tomato Soup\n\nSimmer tomatoes.")]
    [InlineData("", "")]
    public async Task CreateRecipeAsync_ValidInput_ReturnsCreatedRecipe(
        string shortDescription,
        string details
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
            .ReturnsLazily(call =>
            {
                CreateRecipeArgs args = call.GetArgument<CreateRecipeArgs>(2)!;
                return Task.FromResult<RecipeCreateResult>(
                    new SuccessResult<RecipeDao>(
                        CreateRecipe(
                            name: args.Name,
                            shortDescription: args.ShortDescription,
                            details: args.Details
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
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData("long", "details")]
    public async Task CreateRecipeAsync_InvalidField_ReturnsValidation(string value, string field)
    {
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["name"] = "Tomato Soup",
            ["shortDescription"] = "Warm and comforting",
            ["details"] = "# Tomato Soup",
        };
        arguments[field] = value == "long" ? new string('a', 1_048_577) : value;

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.CreateRecipe,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(field, GetErrorDetails(result).GetProperty("field").GetString());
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
        IRecipesService recipesService = CreateUpdateRecipeService(CreateRecipe());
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
        JsonElement structured = GetStructured(result);
        Assert.Equal(expectedName, structured.GetProperty("name").GetString());
        Assert.Equal(
            expectedShortDescription,
            structured.GetProperty("shortDescription").GetString()
        );
        Assert.Equal(expectedDetails, structured.GetProperty("details").GetString());
    }

    [Theory]
    [InlineData("no_fields", "validation_error", null)]
    [InlineData("null_name", "validation_error", "name")]
    [InlineData("missing_version", "validation_error", "version")]
    [InlineData("invalid_key", "not_found", null)]
    public async Task UpdateRecipeAsync_InvalidInput_ReturnsError(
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
            case "null_name":
                arguments["name"] = null;
                break;
            case "missing_version":
                arguments["version"] = "";
                arguments["name"] = "Renamed";
                break;
            case "invalid_key":
                arguments["recipeKey"] = "not-a-key";
                arguments["name"] = "Renamed";
                break;
        }

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.UpdateRecipe,
            arguments
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task UpdateRecipeAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IRecipesService recipesService = CreateUpdateRecipeService(
            CreateRecipe(),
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
    public async Task DeleteRecipeAsync_ValidInput_ReturnsPlainSuccess()
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult<RecipeDeleteResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            RecipesTools.ToolNames.DeleteRecipe,
            new { recipeKey = "key-20", version = "v1" },
            recipesService: recipesService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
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
        Func<RecipeDao, UpdateRecipeArgs, RecipeUpdateResult>? respond = null
    )
    {
        IRecipesService recipesService = A.Fake<IRecipesService>();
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
                UpdateRecipeArgs updateArgs = call.GetArgument<UpdateRecipeArgs>(3)!;
                RecipeUpdateResult result = respond is not null
                    ? respond(current, updateArgs)
                    : new SuccessResult<RecipeDao>(
                        CreateRecipe(
                            id: current.Id,
                            bookId: current.BookId,
                            name: updateArgs.Name,
                            shortDescription: updateArgs.ShortDescription,
                            details: updateArgs.Details,
                            concurrencyTag: "v2",
                            mayEdit: current.MayEdit
                        )
                    );
                return Task.FromResult(result);
            });
        return recipesService;
    }
}
