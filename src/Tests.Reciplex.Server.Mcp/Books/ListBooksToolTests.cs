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

public sealed class ListBooksToolTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);

    [Fact]
    public async Task ListBooksAsync_AccessibleBooks_ReturnsPageWithPermissionsAndSharing()
    {
        IUsersService usersService = CreateAliceUsersService();
        List<RecipeBookDao> books =
        [
            CreateBook(
                id: 10,
                ownerUserId: 1,
                name: "Alice's Book",
                shareKey: "share/key?v=1",
                mayShare: true
            ),
            CreateBook(
                id: 11,
                ownerUserId: 99,
                name: "Shared Book",
                shareKey: "shared-secret",
                mayEdit: true,
                mayDelete: false,
                mayShare: false,
                mayManageAccess: false
            ),
            CreateBook(id: 12, ownerUserId: 1, name: "Private Book", shareKey: "", mayShare: true),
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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
            CreateBook(id: 10, ownerUserId: 1, shareKey: "share-key", mayShare: true),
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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
            CreateBook(id: 1, ownerUserId: 1),
            CreateBook(id: 2, ownerUserId: 1),
            CreateBook(id: 3, ownerUserId: 1),
            CreateBook(id: 4, ownerUserId: 1),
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

        CallToolResult firstResult = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult secondResult = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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
            CreateBook(id: 1, ownerUserId: 1),
            CreateBook(id: 2, ownerUserId: 1),
        ]);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListBooksTool.ToolName,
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
