using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class BooksToolsTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);
    private static readonly Instant Updated = Instant.FromUnixTimeSeconds(1_700_000_130);

    [Fact]
    public async Task CreateBookAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task CreateBookAsync_ValidInput_ReturnsCreatedBookAndCreatesForResolvedAccount()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            out Func<(long UserId, CreateRecipeBookArgs Args)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", structured.GetProperty("name").GetString());
        Assert.Equal("Weeknight dinners", structured.GetProperty("shortDescription").GetString());
        Assert.True(structured.GetProperty("owned").GetBoolean());
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:13:20Z", structured.GetProperty("created").GetString());
        Assert.Equal("2023-11-14T22:15:00Z", structured.GetProperty("lastModified").GetString());
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        Assert.True(permissions.GetProperty("mayDelete").GetBoolean());
        Assert.True(permissions.GetProperty("mayShare").GetBoolean());
        Assert.True(permissions.GetProperty("mayManageAccess").GetBoolean());
        Assert.False(permissions.TryGetProperty("mayView", out _));
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.False(sharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharing.TryGetProperty("shareUrl", out _));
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
        (long UserId, CreateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("Alice's Book", captured.Value.Args.Name);
        Assert.Equal("Weeknight dinners", captured.Value.Args.ShortDescription);
    }

    [Fact]
    public async Task CreateBookAsync_EmptyShortDescription_ReturnsCreatedBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?> { ["name"] = "Alice's Book", ["shortDescription"] = "" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("", GetStructured(result).GetProperty("shortDescription").GetString());
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData(" ", "name")]
    [InlineData("long", "name")]
    [InlineData("long", "shortDescription")]
    public async Task CreateBookAsync_InvalidField_ReturnsValidationError(
        string value,
        string field
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");
        Dictionary<string, object?> arguments = new()
        {
            ["name"] = "Alice's Book",
            ["shortDescription"] = "Weeknight dinners",
        };
        arguments[field] =
            value == "long"
                ? (field == "name" ? new string('a', 129) : new string('a', 257))
                : value;

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(field, GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task CreateBookAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, ValidationFailureResult> invalid =
            new ValidationFailureResult(
                new Dictionary<string, string[]> { ["Name"] = ["Book name is required."] }
            );
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("name", details.GetProperty("field").GetString());
        Assert.Equal("Book name is required.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task CreateBookAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
                ["extra"] = true,
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateBookAsync_ExplicitAccount_CreatesForThatAccount()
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
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(
            out Func<(long UserId, CreateRecipeBookArgs Args)?> getCaptured,
            ownerUserId: 2
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
                ["account"] = "key-2",
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.True(GetStructured(result).GetProperty("owned").GetBoolean());
        (long UserId, CreateRecipeBookArgs Args)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Value.UserId);
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateBookAsync_NoAccounts_ReturnsAccountRequired()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
            }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateBookAsync_ForeignExplicitAccount_ReturnsNotFound()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
                ["account"] = "key-99",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateBookAsync_WithoutBooksWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.CreateBook,
            new Dictionary<string, object?>
            {
                ["name"] = "Alice's Book",
                ["shortDescription"] = "Weeknight dinners",
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipeBooksService CreateValidatingRecipeBooksService(
        out Func<(long UserId, CreateRecipeBookArgs Args)?> getCaptured,
        long ownerUserId = 1
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        (long UserId, CreateRecipeBookArgs Args)? captured = null;
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                long userId = call.GetArgument<long>(0);
                CreateRecipeBookArgs? args =
                    call.GetArgument<CreateRecipeBookArgs>(1)
                    ?? throw new InvalidOperationException("Expected create book arguments.");
                captured = (userId, args);
                List<ValidationFailure> failures = [];
                if (string.IsNullOrWhiteSpace(args.Name) || args.Name.Length > 128)
                {
                    failures.Add(new("Name", "Book name is invalid."));
                }

                if (args.ShortDescription.Length > 256)
                {
                    failures.Add(new("ShortDescription", "Book short description is invalid."));
                }

                ValidationResult validation = new(failures);
                DatabaseResultVariant<
                    SuccessResult<RecipeBookDao>,
                    ValidationFailureResult
                > result = validation.IsValid
                    ? new SuccessResult<RecipeBookDao>(
                        CreateBookForCreate(
                            ownerUserId: ownerUserId,
                            name: args.Name,
                            shortDescription: args.ShortDescription
                        )
                    )
                    : new ValidationFailureResult(validation.ToDictionary());
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipeBooksService;
    }

    private static RecipeBookDao CreateBookForCreate(
        long ownerUserId,
        string name,
        string shortDescription
    )
    {
        return new RecipeBookDao
        {
            Id = 10,
            Name = name,
            ShortDescription = shortDescription,
            OwningUserId = ownerUserId,
            ConcurrencyTag = "v1",
            LastModified = LastModified,
            Created = Created,
            MayEditBook = true,
            MayDeleteBook = true,
            MayShareBook = true,
            MayManageAccess = true,
            ShareKey = "",
        };
    }

    [Fact]
    public async Task DeleteBookAsync_ValidInput_DeletesBookAndReturnsPlainSuccess()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateDeleteRecipeBooksService(
            new EmptySuccessResult(),
            out Func<(long BookId, long UserId, string Version)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        (long BookId, long UserId, string Version)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("v1", captured.Value.Version);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task DeleteBookAsync_MissingVersion_ReturnsValidationErrorWithoutDeleting(
        string? version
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = version }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("version", details.GetProperty("field").GetString());
        Assert.Equal("Version is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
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
    public async Task DeleteBookAsync_InvalidBookKey_ReturnsNotFound(string bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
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
    public async Task DeleteBookAsync_MissingBookKey_ReturnsValidationError(string? bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteBookAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateDeleteRecipeBooksService(
            new NotFoundResult(),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DeleteBookAsync_WithoutDeletePermission_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateDeleteRecipeBooksService(
            new ForbiddenResult(),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task DeleteBookAsync_StaleVersionWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult(CurrentConcurrencyTag: "v2");
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(10, 1, "v1", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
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
    public async Task DeleteBookAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(10, 1, "v1", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> current =
            new SuccessResult<RecipeBookDao>(
                new RecipeBookDao
                {
                    Id = 10,
                    Name = "Alice's Book",
                    ShortDescription = "Initial description",
                    OwningUserId = 1,
                    ConcurrencyTag = "v2",
                    Created = Instant.FromUnixTimeSeconds(1_700_000_000),
                    LastModified = Instant.FromUnixTimeSeconds(1_700_000_100),
                    MayEditBook = true,
                    MayDeleteBook = true,
                    MayShareBook = true,
                    MayManageAccess = true,
                    ShareKey = "",
                }
            );
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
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
    public async Task DeleteBookAsync_ConflictWithoutTagAndUnreadableBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(10, 1, "v1", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
    }

    [Fact]
    public async Task DeleteBookAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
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
                recipeBooksService.QueueRecipeBookDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteBookAsync_ExplicitAccount_DeletesForThatAccount()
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
        IRecipeBooksService recipeBooksService = CreateDeleteRecipeBooksService(
            new EmptySuccessResult(),
            out Func<(long BookId, long UserId, string Version)?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["account"] = "key-2",
            }
        );

        Assert.NotEqual(true, result.IsError);
        (long BookId, long UserId, string Version)? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Value.UserId);
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteBookAsync_NoAccounts_ReturnsAccountRequired()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteBookAsync_ForeignExplicitAccount_ReturnsNotFound()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["account"] = "key-99",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteBookAsync_WithoutBooksWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task DeleteBookAsync_GatewayDescriptor_IsDestructiveWithExpectedInputs()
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
            new Dictionary<string, object?> { ["name"] = BooksTools.ToolNames.DeleteBook }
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

    [Fact]
    public async Task DeleteBookAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DeleteBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipeBooksService CreateDeleteRecipeBooksService(
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result,
        out Func<(long BookId, long UserId, string Version)?> getCaptured
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        (long BookId, long UserId, string Version)? captured = null;
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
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
                    call.GetArgument<string>(2)
                        ?? throw new InvalidOperationException("Expected version argument.")
                );
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipeBooksService;
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_ValidInput_ClearsShareLinkAndReturnsBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao updated = CreateShareLinkBook(
            concurrencyTag: "v2",
            shareKey: "",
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("v2", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:15:30Z", structured.GetProperty("lastModified").GetString());
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.False(sharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharing.TryGetProperty("shareUrl", out _));
        (long BookId, long UserId, string Version, BookShareKeyUpdateKind Kind)? captured =
            getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(10, captured.Value.BookId);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("v1", captured.Value.Version);
        Assert.Equal(BookShareKeyUpdateKind.Clear, captured.Value.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task DisableBookShareLinkAsync_MissingVersion_ReturnsValidationErrorWithoutUpdating(
        string? version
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = version }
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
    [InlineData("key--1")]
    public async Task DisableBookShareLinkAsync_InvalidBookKey_ReturnsNotFound(string bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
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

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task DisableBookShareLinkAsync_MissingBookKey_ReturnsValidationError(
        string? bookKey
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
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
    public async Task DisableBookShareLinkAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(new NotFoundResult(), out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_WithoutManageAccessPermission_ReturnsForbidden()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_StaleVersionWithCurrentTag_ReturnsVersionConflict()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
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
    public async Task DisableBookShareLinkAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao current = CreateShareLinkBook(concurrencyTag: "v2");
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
                    BookShareKeyUpdateKind.Clear,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_ValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new ValidationFailureResult(
                new Dictionary<string, string[]> { ["ConcurrencyTag"] = ["Version is invalid."] }
            ),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("concurrencyTag", details.GetProperty("field").GetString());
        Assert.Equal("Version is invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_ConflictWithoutTagAndUnreadableBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(new ConflictResult(), out _);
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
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
    public async Task DisableBookShareLinkAsync_ExplicitAccount_UpdatesForThatAccount()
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
            new SuccessResult<RecipeBookDao>(
                CreateShareLinkBook(ownerUserId: 2, concurrencyTag: "v2")
            ),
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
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
    public async Task DisableBookShareLinkAsync_NoAccounts_ReturnsAccountRequired()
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_WithoutBooksWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.DisableBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task DisableBookShareLinkAsync_GatewayDescriptor_IsDestructiveWithExpectedInputs()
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
            new Dictionary<string, object?> { ["name"] = BooksTools.ToolNames.DisableBookShareLink }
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

    private static RecipeBookDao CreateShareLinkBook(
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

    [Fact]
    public async Task GetBookAsync_AccessibleBook_ReturnsBookWithPermissionsAndSharing()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateGetBook(
            id: 10,
            ownerUserId: 1,
            name: "Alice's Book",
            shareKey: "share/key?v=1",
            mayShare: true
        );
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(book);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", structured.GetProperty("name").GetString());
        Assert.Equal("Book description", structured.GetProperty("shortDescription").GetString());
        Assert.True(structured.GetProperty("owned").GetBoolean());
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:13:20Z", structured.GetProperty("created").GetString());
        Assert.Equal("2023-11-14T22:15:00Z", structured.GetProperty("lastModified").GetString());
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        Assert.True(permissions.GetProperty("mayDelete").GetBoolean());
        Assert.True(permissions.GetProperty("mayShare").GetBoolean());
        Assert.True(permissions.GetProperty("mayManageAccess").GetBoolean());
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.True(sharing.GetProperty("enabled").GetBoolean());
        Assert.Equal(
            $"{host.BaseAddress.GetLeftPart(UriPartial.Authority)}/books/key-10/invitation/share%2Fkey%3Fv%3D1",
            sharing.GetProperty("shareUrl").GetString()
        );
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
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetBookAsync_SharedBookWithoutSharePermission_OmitsShareUrl()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateGetBook(
            id: 11,
            ownerUserId: 99,
            shareKey: "shared-secret",
            mayEdit: true,
            mayDelete: false,
            mayShare: false,
            mayManageAccess: false
        );
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(book);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-11" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.GetProperty("owned").GetBoolean());
        JsonElement permissions = structured.GetProperty("permissions");
        Assert.True(permissions.GetProperty("mayEdit").GetBoolean());
        Assert.False(permissions.GetProperty("mayDelete").GetBoolean());
        Assert.False(permissions.GetProperty("mayShare").GetBoolean());
        Assert.False(permissions.GetProperty("mayManageAccess").GetBoolean());
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.True(sharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharing.TryGetProperty("shareUrl", out _));
    }

    [Fact]
    public async Task GetBookAsync_SharingDisabled_OmitsShareUrl()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateGetBook(id: 10, ownerUserId: 1, shareKey: "", mayShare: true);
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(book);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement sharing = GetStructured(result).GetProperty("sharing");
        Assert.False(sharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharing.TryGetProperty("shareUrl", out _));
    }

    [Fact]
    public async Task GetBookAsync_BehindTrustedProxy_UsesForwardedHeadersForShareUrl()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(
            CreateGetBook(id: 10, ownerUserId: 1, shareKey: "share-key", mayShare: true)
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService,
            trustForwardedHeaders: true
        );
        await using McpTestClient client = await host.ConnectAsync(
            subject: "alice",
            configureClient: httpClient =>
            {
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-Proto",
                    "https"
                );
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-Host",
                    "recipes.example"
                );
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-For",
                    "203.0.113.10"
                );
            }
        );

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(
            "https://recipes.example/books/key-10/invitation/share-key",
            GetStructured(result).GetProperty("sharing").GetProperty("shareUrl").GetString()
        );
    }

    [Fact]
    public async Task GetBookAsync_MissingBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> missing =
            new NotFoundResult();
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData("key--1")]
    public async Task GetBookAsync_InvalidBookKey_ReturnsNotFound(string bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task GetBookAsync_MissingBookKey_ReturnsValidationError(string? bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetBookAsync_ExplicitAccount_UsesThatAccount()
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
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(
            CreateGetBook(id: 10, ownerUserId: 2)
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["account"] = "key-2" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.True(GetStructured(result).GetProperty("owned").GetBoolean());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 2, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetBookAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task GetBookAsync_NoAccounts_ReturnsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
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
    public async Task GetBookAsync_ForeignExplicitAccount_ReturnsNotFound()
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
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["account"] = "key-99" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetBookAsync_WithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.GetBook,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipeBooksService CreateRecipeBooksService(RecipeBookDao book)
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> result =
            new SuccessResult<RecipeBookDao>(book);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        return recipeBooksService;
    }

    private static RecipeBookDao CreateGetBook(
        long id,
        long ownerUserId,
        string name = "Book",
        string shareKey = "",
        bool mayEdit = true,
        bool mayDelete = true,
        bool mayShare = true,
        bool mayManageAccess = true
    )
    {
        return new RecipeBookDao
        {
            Id = id,
            Name = name,
            ShortDescription = "Book description",
            OwningUserId = ownerUserId,
            ConcurrencyTag = "v1",
            LastModified = LastModified,
            Created = Created,
            MayEditBook = mayEdit,
            MayDeleteBook = mayDelete,
            MayShareBook = mayShare,
            MayManageAccess = mayManageAccess,
            ShareKey = shareKey,
        };
    }

    [Fact]
    public async Task ListBooksAsync_AccessibleBooks_ReturnsPageWithPermissionsAndSharing()
    {
        IUsersService usersService = CreateAliceUsersService();
        List<RecipeBookDao> books =
        [
            CreateGetBook(
                id: 10,
                ownerUserId: 1,
                name: "Alice's Book",
                shareKey: "share/key?v=1",
                mayShare: true
            ),
            CreateGetBook(
                id: 11,
                ownerUserId: 99,
                name: "Shared Book",
                shareKey: "shared-secret",
                mayEdit: true,
                mayDelete: false,
                mayShare: false,
                mayManageAccess: false
            ),
            CreateGetBook(
                id: 12,
                ownerUserId: 1,
                name: "Private Book",
                shareKey: "",
                mayShare: true
            ),
        ];
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(books);
        ListRecipeBooksArgs? capturedArgs = null;
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                capturedArgs = call.GetArgument<ListRecipeBooksArgs>(1);
                return Task.FromResult<
                    DatabaseResultVariant<
                        SuccessResult<List<RecipeBookDao>>,
                        ValidationFailureResult
                    >
                >(new SuccessResult<List<RecipeBookDao>>(books));
            });
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(3, items.Length);

        JsonElement owned = items[0];
        Assert.Equal("key-10", owned.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", owned.GetProperty("name").GetString());
        Assert.Equal("Book description", owned.GetProperty("shortDescription").GetString());
        Assert.True(owned.GetProperty("owned").GetBoolean());
        Assert.Equal("v1", owned.GetProperty("version").GetString());
        Assert.Equal("2023-11-14T22:13:20Z", owned.GetProperty("created").GetString());
        Assert.Equal("2023-11-14T22:15:00Z", owned.GetProperty("lastModified").GetString());
        JsonElement ownedPermissions = owned.GetProperty("permissions");
        Assert.True(ownedPermissions.GetProperty("mayEdit").GetBoolean());
        Assert.True(ownedPermissions.GetProperty("mayDelete").GetBoolean());
        Assert.True(ownedPermissions.GetProperty("mayShare").GetBoolean());
        Assert.True(ownedPermissions.GetProperty("mayManageAccess").GetBoolean());
        JsonElement ownedSharing = owned.GetProperty("sharing");
        Assert.True(ownedSharing.GetProperty("enabled").GetBoolean());
        Assert.Equal(
            $"{host.BaseAddress.GetLeftPart(UriPartial.Authority)}/books/key-10/invitation/share%2Fkey%3Fv%3D1",
            ownedSharing.GetProperty("shareUrl").GetString()
        );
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
            owned.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );

        JsonElement shared = items[1];
        Assert.Equal("key-11", shared.GetProperty("bookKey").GetString());
        Assert.False(shared.GetProperty("owned").GetBoolean());
        JsonElement sharedPermissions = shared.GetProperty("permissions");
        Assert.True(sharedPermissions.GetProperty("mayEdit").GetBoolean());
        Assert.False(sharedPermissions.GetProperty("mayDelete").GetBoolean());
        Assert.False(sharedPermissions.GetProperty("mayShare").GetBoolean());
        Assert.False(sharedPermissions.GetProperty("mayManageAccess").GetBoolean());
        JsonElement sharedSharing = shared.GetProperty("sharing");
        Assert.True(sharedSharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharedSharing.TryGetProperty("shareUrl", out _));

        JsonElement privateBook = items[2];
        Assert.False(privateBook.GetProperty("sharing").GetProperty("enabled").GetBoolean());
        Assert.False(privateBook.GetProperty("sharing").TryGetProperty("shareUrl", out _));

        Assert.NotNull(capturedArgs);
        Assert.Null(capturedArgs.AfterBookKey);
        Assert.Equal(RecordOrdering.ByIdIncreasing, capturedArgs.ResultOrder);
        Assert.Equal(26, capturedArgs.ResultCount);
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    1,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ListBooksAsync_BehindTrustedProxy_UsesForwardedHeadersForShareUrl()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService([
            CreateGetBook(id: 10, ownerUserId: 1, shareKey: "share-key", mayShare: true),
        ]);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService,
            trustForwardedHeaders: true
        );
        await using McpTestClient client = await host.ConnectAsync(
            subject: "alice",
            configureClient: httpClient =>
            {
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-Proto",
                    "https"
                );
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-Host",
                    "recipes.example"
                );
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Forwarded-For",
                    "203.0.113.10"
                );
            }
        );

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(
            "https://recipes.example/books/key-10/invitation/share-key",
            GetStructured(result)
                .GetProperty("items")[0]
                .GetProperty("sharing")
                .GetProperty("shareUrl")
                .GetString()
        );
    }

    [Fact]
    public async Task ListBooksAsync_WithLimitAndCursor_ReturnsPagesInOrder()
    {
        IUsersService usersService = CreateAliceUsersService();
        List<RecipeBookDao> allBooks =
        [
            CreateGetBook(id: 1, ownerUserId: 1),
            CreateGetBook(id: 2, ownerUserId: 1),
            CreateGetBook(id: 3, ownerUserId: 1),
            CreateGetBook(id: 4, ownerUserId: 1),
        ];
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                ListRecipeBooksArgs args = call.GetArgument<ListRecipeBooksArgs>(1)!;
                long after = args.AfterBookKey ?? 0;
                List<RecipeBookDao> page =
                [
                    .. allBooks.Where(book => book.Id > after).Take(args.ResultCount),
                ];
                return Task.FromResult<
                    DatabaseResultVariant<
                        SuccessResult<List<RecipeBookDao>>,
                        ValidationFailureResult
                    >
                >(new SuccessResult<List<RecipeBookDao>>(page));
            });
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult firstResult = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );
        JsonElement firstPage = GetStructured(firstResult);
        Assert.Equal(
            ["key-1", "key-2"],
            firstPage
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("bookKey").GetString()!)
                .ToArray()
        );
        string cursor = firstPage.GetProperty("nextCursor").GetString()!;
        Assert.Equal("key-2", cursor);

        CallToolResult secondResult = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor }
        );
        JsonElement secondPage = GetStructured(secondResult);
        Assert.Equal(
            ["key-3", "key-4"],
            secondPage
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("bookKey").GetString()!)
                .ToArray()
        );
        Assert.False(secondPage.TryGetProperty("nextCursor", out _));

        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    1,
                    A<ListRecipeBooksArgs>.That.Matches(args =>
                        args.AfterBookKey == 2
                        && args.ResultOrder == RecordOrdering.ByIdIncreasing
                        && args.ResultCount == 3
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ListBooksAsync_ExactPageSize_HasNoNextCursor()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService([
            CreateGetBook(id: 1, ownerUserId: 1),
            CreateGetBook(id: 2, ownerUserId: 1),
        ]);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(2, structured.GetProperty("items").GetArrayLength());
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [InlineData("limit", 0)]
    [InlineData("limit", 101)]
    [InlineData("cursor", " ")]
    [InlineData("cursor", "not-a-key")]
    public async Task ListBooksAsync_InvalidPagingArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(argumentName, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBooksAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["extra"] = true }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task ListBooksAsync_NoAccounts_ReturnsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBooksAsync_MultipleAccounts_ReturnsAccountAmbiguous()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(
                Task.FromResult(
                    new List<UserDao>
                    {
                        new()
                        {
                            Id = 1,
                            DisplayName = "Alice",
                            ConcurrencyTag = "v1",
                        },
                        new()
                        {
                            Id = 2,
                            DisplayName = "Alice Work",
                            ConcurrencyTag = "v2",
                        },
                    }
                )
            );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.AccountAmbiguousCode);
        Assert.Equal(2, GetErrorDetails(result).GetProperty("accounts").GetArrayLength());
    }

    [Fact]
    public async Task ListBooksAsync_ForeignExplicitAccount_ReturnsNotFound()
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
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["account"] = "key-99" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBooksAsync_ExplicitAccount_ListsThatAccountBooks()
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
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<List<RecipeBookDao>>, ValidationFailureResult> empty =
            new SuccessResult<List<RecipeBookDao>>([]);
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(empty));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["account"] = "key-2" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Empty(GetStructured(result).GetProperty("items").EnumerateArray());
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    2,
                    A<ListRecipeBooksArgs>._,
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
    public async Task ListBooksAsync_WithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IRecipeBooksService CreateRecipeBooksService(List<RecipeBookDao> books)
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<List<RecipeBookDao>>, ValidationFailureResult> result =
            new SuccessResult<List<RecipeBookDao>>(books);
        A.CallTo(() =>
                recipeBooksService.ListRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));
        return recipeBooksService;
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ValidInput_RegeneratesShareLinkAndReturnsBook()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao updated = CreateShareLinkBook(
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task RotateBookShareLinkAsync_MissingVersion_ReturnsValidationErrorWithoutUpdating(
        string? version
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = version }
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
    [InlineData("key--1")]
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task RotateBookShareLinkAsync_MissingBookKey_ReturnsValidationError(
        string? bookKey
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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
        RecipeBookDao current = CreateShareLinkBook(concurrencyTag: "v2");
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(
            new ValidationFailureResult(
                new Dictionary<string, string[]> { ["ConcurrencyTag"] = ["Version is invalid."] }
            ),
            out _
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("concurrencyTag", details.GetProperty("field").GetString());
        Assert.Equal("Version is invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task RotateBookShareLinkAsync_ConflictWithoutTagAndUnreadableBook_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = CreateShareKeyService(new ConflictResult(), out _);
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["version"] = "v1" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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
            new SuccessResult<RecipeBookDao>(
                CreateShareLinkBook(ownerUserId: 2, concurrencyTag: "v2")
            ),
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.RotateBookShareLink,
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
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = BooksTools.ToolNames.RotateBookShareLink }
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

    [Fact]
    public async Task UpdateBookAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task UpdateBookAsync_MissingVersion_ReturnsValidationErrorWithoutReadingBook(
        string? version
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = version,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
    [InlineData("key--1")]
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task UpdateBookAsync_MissingBookKey_ReturnsValidationError(string? bookKey)
    {
        IUsersService usersService = CreateAliceUsersService();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_ReadOnlyBook_ReturnsForbidden()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateUpdateBook(ownerUserId: 99, mayEdit: false);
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
    public async Task UpdateBookAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateUpdateBook();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, NotFoundResult> current =
            new SuccessResult<RecipeBookDao>(book);
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        DatabaseResultVariant<
            SuccessResult<RecipeBookDao>,
            NotFoundResult,
            ForbiddenResult,
            ValidationFailureResult,
            ConflictResult
        > invalid = new ValidationFailureResult(
            new Dictionary<string, string[]>
            {
                ["ShortDescription"] = ["Short description is invalid."],
            }
        );
        A.CallTo(() =>
                recipeBooksService.UpdateRecipeBookAsync(
                    10,
                    1,
                    A<UpdateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["version"] = "v1",
                ["name"] = "Renamed Book",
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("shortDescription", details.GetProperty("field").GetString());
        Assert.Equal("Short description is invalid.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UpdateBookAsync_StaleVersionWithCurrentTag_ReturnsVersionConflict()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateUpdateBook(concurrencyTag: "v2");
        IRecipeBooksService recipeBooksService = CreateValidatingRecipeBooksService(book, out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
                RecipeBookDao current = CreateUpdateBook(
                    concurrencyTag: getCount++ == 0 ? "v2" : "v3"
                );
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
                        ? new SuccessResult<RecipeBookDao>(CreateUpdateBook())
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
        RecipeBookDao book = CreateUpdateBook(ownerUserId: 2);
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.UpdateBook,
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
                ValidationResult validation = new UpdateRecipeBookArgsValidator().Validate(args);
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
                        CreateUpdateBook(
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

    private static RecipeBookDao CreateUpdateBook(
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
