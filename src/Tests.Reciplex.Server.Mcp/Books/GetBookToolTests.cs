using System.Text.Json;
using FakeItEasy;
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

public sealed class GetBookToolTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);

    [Fact]
    public async Task GetBookAsync_AccessibleBook_ReturnsBookWithPermissionsAndSharing()
    {
        IUsersService usersService = CreateAliceUsersService();
        RecipeBookDao book = CreateBook(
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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
        RecipeBookDao book = CreateBook(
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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
        RecipeBookDao book = CreateBook(id: 10, ownerUserId: 1, shareKey: "", mayShare: true);
        IRecipeBooksService recipeBooksService = CreateRecipeBooksService(book);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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
            CreateBook(id: 10, ownerUserId: 1, shareKey: "share-key", mayShare: true)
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData("key-")]
    [InlineData("not-a-key")]
    [InlineData(" ")]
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(result, McpToolException.NotFoundCode);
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
            CreateBook(id: 10, ownerUserId: 2)
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            GetBookTool.ToolName,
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

    private static RecipeBookDao CreateBook(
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
}
