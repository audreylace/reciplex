using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Books;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Books;

public sealed class UpdateBookToolTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);
    private static readonly Instant Updated = Instant.FromUnixTimeSeconds(1_700_000_130);

    [Fact]
    public async Task UpdateBookAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task UpdateBookAsync_NameOnly_PreservesShortDescription()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Renamed Book", structured.GetProperty("name").GetString());
        Assert.Equal("Initial description", structured.GetProperty("shortDescription").GetString());
        Assert.True(structured.GetProperty("owned").GetBoolean());
        Assert.Equal("v2", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:13:20Z", structured.GetProperty("created").GetString());
        Assert.Equal("2023-11-14T22:15:30Z", structured.GetProperty("lastModified").GetString());
        Assert.False(structured.GetProperty("permissions").TryGetProperty("mayView", out _));
        Assert.Equal(
            [
                "bookKey",
                "created",
                "lastModified",
                "name",
                "owned",
                "permissions",
                "sharing",
                "shortDescription",
                "version",
            ],
            structured.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("Renamed Book", captured.Value.Args.Name);
        Assert.Equal("Initial description", captured.Value.Args.ShortDescription);
        Assert.Equal("v1", captured.Value.Args.ConcurrencyTag);
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateBookAsync_ShortDescriptionOnly_PreservesName()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["shortDescription"] = "Updated description",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("Alice's Book", structured.GetProperty("name").GetString());
        Assert.Equal("Updated description", structured.GetProperty("shortDescription").GetString());
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal("Alice's Book", captured.Value.Args.Name);
        Assert.Equal("Updated description", captured.Value.Args.ShortDescription);
    }

    [Fact]
    public async Task UpdateBookAsync_BothFields_UpdatesBoth()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
                ["shortDescription"] = "Updated description",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("Renamed Book", structured.GetProperty("name").GetString());
        Assert.Equal("Updated description", structured.GetProperty("shortDescription").GetString());
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal("Renamed Book", captured.Value.Args.Name);
        Assert.Equal("Updated description", captured.Value.Args.ShortDescription);
    }

    [Fact]
    public async Task UpdateBookAsync_EmptyShortDescription_UpdatesShortDescriptionToEmpty()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["shortDescription"] = "",
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("", GetStructured(result).GetProperty("shortDescription").GetString());
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal("", captured.Value.Args.ShortDescription);
    }

    [Fact]
    public async Task UpdateBookAsync_NoMutableFields_ReturnsValidationErrorWithoutReadingBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(
            "At least one of name or shortDescription is required.",
            GetErrorDetails(result).GetProperty("message").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("name", "Name must not be null.")]
    [InlineData("shortDescription", "Short description must not be null.")]
    public async Task UpdateBookAsync_ExplicitNullField_ReturnsValidationError(
        string field,
        string expectedMessage
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                [field] = null,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(field, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_EmptyVersion_ReturnsValidationErrorWithoutReadingBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("version", GetErrorDetails(result).GetProperty("field").GetString());
        Assert.Equal(
            "Version is required.",
            GetErrorDetails(result).GetProperty("message").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData(" ", "name")]
    [InlineData("long", "name")]
    [InlineData("long", "shortDescription")]
    public async Task UpdateBookAsync_InvalidField_ReturnsValidationError(
        string value,
        string field
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(book, out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["version"] = "v1",
        };
        arguments[field] =
            value == "long"
                ? new string(
                    'a',
                    field == "name"
                        ? RecipeBookDbObject.NameMaxLength + 1
                        : RecipeBookDbObject.ShortDescriptionMaxLength + 1
                )
                : value;

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(field, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_MissingBook_ReturnsNotFoundWithoutUpdating()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    public async Task UpdateBookAsync_InvalidBookKey_ReturnsNotFound(string bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_ReadOnlyBook_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook(ownerUserId: 99, mayEdit: false);
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out _,
            accountUserId: 1
        );
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > forbidden = new ForbiddenResult();
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(forbidden));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task UpdateBookAsync_BookDisappearsBeforeUpdate_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(book, out _);
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > missing = new NotFoundResult();
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task UpdateBookAsync_StaleVersionWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook(concurrencyTag: "v2");
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(book, out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateBookAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        int getCount = 0;
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .ReturnsLazily(call =>
            {
                RecipeBookDao current = CreateBook(concurrencyTag: getCount++ == 0 ? "v2" : "v3");
                DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> found =
                    new SuccessResult<RecipeBookDao>(current);
                return Task.FromResult(found);
            });
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    10,
                    1,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.Equal("v3", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task UpdateBookAsync_ConflictWithoutTagAndUnreadableBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        int getCount = 0;
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .ReturnsLazily(call =>
            {
                DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> result =
                    getCount++ == 0
                        ? new SuccessResult<RecipeBookDao>(CreateBook())
                        : new NotFoundResult();
                return Task.FromResult(result);
            });
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    10,
                    1,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
    }

    [Fact]
    public async Task UpdateBookAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_ExplicitAccount_UpdatesForThatAccount()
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
        RecipeBookDao book = CreateBook(ownerUserId: 2);
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            book,
            out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured,
            accountUserId: 2
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
                ["account"] = "key-2",
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.True(GetStructured(result).GetProperty("owned").GetBoolean());
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Value.UserId);
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_NoAccounts_ReturnsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_ForeignExplicitAccount_ReturnsNotFound()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > forbidden = new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 99, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(forbidden));
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
                ["account"] = "key-99",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_WithoutBooksWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateBookTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipeBooksService CreateValidatingRecipeBooksService(
        RecipeBookDao book,
        out Func<(long BookId, long UserId, UpdateRecipeBookArgs Args)?> getCaptured,
        long accountUserId = 1
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> found =
            new SuccessResult<RecipeBookDao>(book);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(
                    book.Id,
                    accountUserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(found));
        (long BookId, long UserId, UpdateRecipeBookArgs Args)? captured = null;
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                long bookId = call.GetArgument<long>(0);
                long userId = call.GetArgument<long>(1);
                UpdateRecipeBookArgs? args =
                    call.GetArgument<UpdateRecipeBookArgs>(2)
                    ?? throw new InvalidOperationException("Expected update book arguments.");
                captured = (bookId, userId, args);
                List<ValidationFailure> failures = [];
                if (string.IsNullOrWhiteSpace(args.Name))
                {
                    failures.Add(new("Name", "Book name is required."));
                }
                else if (args.Name.Length > RecipeBookDbObject.NameMaxLength)
                {
                    failures.Add(new("Name", "Book name is too long."));
                }

                if (args.ShortDescription.Length > RecipeBookDbObject.ShortDescriptionMaxLength)
                {
                    failures.Add(new("ShortDescription", "Book short description is too long."));
                }

                if (string.IsNullOrEmpty(args.ConcurrencyTag))
                {
                    failures.Add(new("ConcurrencyTag", "Version is required."));
                }

                ValidationResult validation = new(failures);
                DatabaseResultVariant<
                    SuccessResult<RecipeBookDao>,
                    NotFoundResult,
                    ForbiddenResult,
                    ValidationFailureResult,
                    ConflictResult
                > result;
                if (!validation.IsValid)
                {
                    result = new ValidationFailureResult(validation.ToDictionary());
                }
                else if (args.ConcurrencyTag != book.ConcurrencyTag)
                {
                    result = new ConflictResult(book.ConcurrencyTag);
                }
                else
                {
                    result = new SuccessResult<RecipeBookDao>(
                        CreateBook(
                            id: book.Id,
                            ownerUserId: book.OwningUserId,
                            name: args.Name,
                            shortDescription: args.ShortDescription,
                            concurrencyTag: "v2",
                            mayEdit: book.MayEditBook,
                            mayDelete: book.MayDeleteBook,
                            mayShare: book.MayShareBook,
                            mayManageAccess: book.MayManageAccess,
                            shareKey: book.ShareKey,
                            lastModified: Updated
                        )
                    );
                }

                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipeBooksService;
    }

    private static RecipeBookDao CreateBook(
        long id = 10,
        long ownerUserId = 1,
        string name = "Alice's Book",
        string shortDescription = "Initial description",
        string concurrencyTag = "v1",
        bool mayEdit = true,
        bool mayDelete = true,
        bool mayShare = true,
        bool mayManageAccess = true,
        string shareKey = "",
        Instant? lastModified = null
    )
    {
        return new RecipeBookDao
        {
            Id = id,
            Name = name,
            ShortDescription = shortDescription,
            OwningUserId = ownerUserId,
            ConcurrencyTag = concurrencyTag,
            LastModified = lastModified ?? LastModified,
            Created = Created,
            MayEditBook = mayEdit,
            MayDeleteBook = mayDelete,
            MayShareBook = mayShare,
            MayManageAccess = mayManageAccess,
            ShareKey = shareKey,
        };
    }
}
