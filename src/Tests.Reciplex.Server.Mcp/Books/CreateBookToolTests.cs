using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Books;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Books;

public sealed class CreateBookToolTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);

    [Fact]
    public async Task CreateBookAsync_WithBooksWriteButWithoutBooksReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateBookTool.ToolName,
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
                        CreateBook(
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

    private static RecipeBookDao CreateBook(long ownerUserId, string name, string shortDescription)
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
}
