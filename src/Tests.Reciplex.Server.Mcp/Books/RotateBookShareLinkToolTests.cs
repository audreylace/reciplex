using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Books;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Books;

public sealed class RotateBookShareLinkToolTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);

    [Fact]
    public async Task RotateBookShareLinkAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ValidInput_RegeneratesShareLinkAndReturnsBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao updated = CreateBook(
            concurrencyTag: "v2",
            shareKey: "new/share?key",
            lastModified: Instant.FromUnixTimeSeconds(1_700_000_130)
        );
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new SuccessResult<RecipeBookDao>(updated),
            out Func<(
                long BookId,
                long UserId,
                string Version,
                BookShareKeyUpdateKind Kind
            )?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("v2", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:15:30Z", structured.GetProperty("lastModified").GetString());
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.True(sharing.GetProperty("enabled").GetBoolean());
        Assert.Equal(
            $"{host.BaseAddress.GetLeftPart(UriPartial.Authority)}/books/key-10/invitation/new%2Fshare%3Fkey",
            sharing.GetProperty("shareUrl").GetString()
        );
        (long BookId, long UserId, string Version, BookShareKeyUpdateKind Kind)? captured =
            getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("v1", captured.Value.Version);
        Assert.Equal(BookShareKeyUpdateKind.Regenerate, captured.Value.Kind);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_EmptyVersion_ReturnsValidationErrorWithoutUpdating()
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
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("version", details.GetProperty("field").GetString());
        Assert.Equal("Version is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<BookShareKeyUpdateKind>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
    public async Task RotateBookShareLinkAsync_InvalidBookKey_ReturnsNotFound(string bookKey)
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
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<BookShareKeyUpdateKind>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(new NotFoundResult(), out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_WithoutManageAccessPermission_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new ForbiddenResult(),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_StaleVersionWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new ConflictResult(CurrentConcurrencyTag: "v2"),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao current = CreateBook(concurrencyTag: "v2");
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    10,
                    1,
                    "v1",
                    BookShareKeyUpdateKind.Regenerate,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> currentResult =
            new SuccessResult<RecipeBookDao>(current);
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(currentResult));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_UnknownArgument_ReturnsValidationError()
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
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<BookShareKeyUpdateKind>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ExplicitAccount_UpdatesForThatAccount()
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
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new SuccessResult<RecipeBookDao>(CreateBook(ownerUserId: 2, concurrencyTag: "v2")),
            out Func<(
                long BookId,
                long UserId,
                string Version,
                BookShareKeyUpdateKind Kind
            )?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["account"] = "key-2",
            }
        );

        Assert.NotEqual(true, result.IsError);
        (long BookId, long UserId, string Version, BookShareKeyUpdateKind Kind)? captured =
            getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Value.UserId);
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_NoAccounts_ReturnsAccountRequired()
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
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_WithoutBooksWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            RotateBookShareLinkTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_GatewayDescriptor_IsDestructiveWithExpectedInputs()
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
            new Dictionary<string, object?> { ["name"] = RotateBookShareLinkTool.ToolName }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.False(annotations.GetProperty("idempotentHint").GetBoolean());
        JsonElement properties = descriptor.GetProperty("inputSchema").GetProperty("properties");
        Assert.True(properties.TryGetProperty("bookKey", out _));
        Assert.True(properties.TryGetProperty("version", out _));
        Assert.True(properties.TryGetProperty("account", out _));
    }

    private static IRecipeBooksService CreateShareKeyService(
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > result,
        out Func<(
            long BookId,
            long UserId,
            string Version,
            BookShareKeyUpdateKind Kind
        )?> getCaptured
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        (long BookId, long UserId, string Version, BookShareKeyUpdateKind Kind)? captured = null;
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<BookShareKeyUpdateKind>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                captured = (
                    call.GetArgument<long>(0),
                    call.GetArgument<long>(1),
                    call.GetArgument<string>(2)
                        ?? throw new InvalidOperationException("Expected version argument."),
                    call.GetArgument<BookShareKeyUpdateKind>(3)
                );
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipeBooksService;
    }

    private static RecipeBookDao CreateBook(
        long id = 10,
        long ownerUserId = 1,
        string concurrencyTag = "v1",
        bool mayShare = true,
        string shareKey = "",
        Instant? lastModified = null
    )
    {
        return new RecipeBookDao
        {
            Id = id,
            Name = "Alice's Book",
            ShortDescription = "Initial description",
            OwningUserId = ownerUserId,
            ConcurrencyTag = concurrencyTag,
            LastModified = lastModified ?? LastModified,
            Created = Created,
            MayEditBook = true,
            MayDeleteBook = true,
            MayShareBook = mayShare,
            MayManageAccess = true,
            ShareKey = shareKey,
        };
    }
}
