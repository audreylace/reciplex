using System.Text.Json;
using FakeItEasy;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Tools.RecipeTestData;

namespace Tests.Reciplex.Server.Mcp.Errors;

public sealed class ConflictMapperTests
{
    private static readonly McpAccountResolver.ResolvedAccount Account = new(1, "key-1", "Alice");

    [Fact]
    public async Task AccountMapAsync_ConflictWithTag_ReturnsCurrentVersionWithoutReread()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        AccountConflictMapper mapper = new(usersService);

        McpToolException exception = await mapper.MapAsync(
            Account,
            new ConflictResult("v2"),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "account", "key-1", "v2");
        A.CallTo(() => usersService.GetUserAsync(A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task AccountMapAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> current =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 1,
                    DisplayName = "Alice",
                    ConcurrencyTag = "v2",
                }
            );
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        AccountConflictMapper mapper = new(usersService);

        McpToolException exception = await mapper.MapAsync(
            Account,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "account", "key-1", "v2");
    }

    [Fact]
    public async Task AccountMapAsync_ConflictWithoutTagAndMissingAccount_ReturnsNotFound()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> missing =
            new UserNotFoundResult(1);
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        AccountConflictMapper mapper = new(usersService);

        McpToolException exception = await mapper.MapAsync(
            Account,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertNotFound(exception, "Account was not found.");
    }

    [Fact]
    public async Task BookMapAsync_ConflictWithTag_ReturnsCurrentVersionWithoutReread()
    {
        IRecipeBooksService service = A.Fake<IRecipeBooksService>();
        BookConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-10",
            10,
            1,
            new ConflictResult("v2"),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "book", "key-10", "v2");
        A.CallTo(() => service.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task BookMapAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IRecipeBooksService service = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> current =
            new SuccessResult<RecipeBookDao>(
                new()
                {
                    Id = 10,
                    Name = "Book",
                    ShortDescription = "",
                    OwningUserId = 1,
                    ConcurrencyTag = "v2",
                    Created = default,
                    LastModified = default,
                    MayEditBook = true,
                    MayDeleteBook = true,
                    MayShareBook = true,
                    MayManageAccess = true,
                    ShareKey = "",
                }
            );
        A.CallTo(() => service.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        BookConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-10",
            10,
            1,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "book", "key-10", "v2");
    }

    [Fact]
    public async Task BookMapAsync_ConflictWithoutTagAndMissingBook_ReturnsNotFound()
    {
        IRecipeBooksService service = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => service.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        BookConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-10",
            10,
            1,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertNotFound(exception, "Book was not found.");
    }

    [Fact]
    public async Task RecipeMapAsync_ConflictWithTag_ReturnsCurrentVersionWithoutReread()
    {
        IRecipesService service = A.Fake<IRecipesService>();
        RecipeConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-20",
            20,
            1,
            new ConflictResult("v2"),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "recipe", "key-20", "v2");
        A.CallTo(() => service.GetRecipeAsync(A<long>._, A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RecipeMapAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IRecipesService service = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> current =
            new SuccessResult<RecipeDao>(CreateRecipe(concurrencyTag: "v2"));
        A.CallTo(() => service.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        RecipeConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-20",
            20,
            1,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertVersionConflict(exception, "recipe", "key-20", "v2");
    }

    [Fact]
    public async Task RecipeMapAsync_ConflictWithoutTagAndMissingRecipe_ReturnsNotFound()
    {
        IRecipesService service = A.Fake<IRecipesService>();
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => service.GetRecipeAsync(20, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        RecipeConflictMapper mapper = new(service);

        McpToolException exception = await mapper.MapAsync(
            "key-20",
            20,
            1,
            new ConflictResult(),
            CancellationToken.None
        );

        AssertNotFound(exception, "Recipe was not found.");
    }

    private static void AssertVersionConflict(
        McpToolException exception,
        string expectedResource,
        string expectedKey,
        string expectedVersion
    )
    {
        Assert.Equal(McpToolException.VersionConflictCode, exception.Code);
        JsonElement details = JsonSerializer.SerializeToElement(exception.Details);
        Assert.Equal(expectedResource, details.GetProperty("resource").GetString());
        Assert.Equal(expectedKey, details.GetProperty("key").GetString());
        Assert.Equal(expectedVersion, details.GetProperty("currentVersion").GetString());
    }

    private static void AssertNotFound(McpToolException exception, string expectedMessage)
    {
        Assert.Equal(McpToolException.NotFoundCode, exception.Code);
        Assert.Equal(expectedMessage, exception.Message);
        Assert.Null(exception.Details);
    }
}
