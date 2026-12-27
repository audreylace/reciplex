using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using NodaTime;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using BookCreateResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookDao>,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using BookDeleteResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.EmptySuccessResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using BookGetResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookDao>,
    Reciplex.Server.Database.Results.NotFoundResult
>;
using BookListResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookDao>>,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using BookUpdateResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookDao>,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ValidationFailureResult,
    Reciplex.Server.Database.Results.ConflictResult
>;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class BooksToolsTests
{
    private static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    private static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);
    private static readonly Instant Updated = Instant.FromUnixTimeSeconds(1_700_000_130);
    private static readonly string[] ReadScopes = [Scopes.BooksRead];
    private static readonly string[] WriteScopes = [Scopes.BooksRead, Scopes.BooksWrite];

    [Fact]
    public async Task ListBooksAsync_AccessibleBooks_ReturnsMappedItemsAndPagingArgs()
    {
        List<RecipeBookDao> books =
        [
            CreateBook(id: 10, ownerUserId: 1, name: "Alice's Book", shareKey: "share/key?v=1"),
            CreateBook(
                id: 11,
                ownerUserId: 99,
                name: "Shared Book",
                shareKey: "shared-secret",
                mayDelete: false,
                mayShare: false,
                mayManageAccess: false
            ),
        ];
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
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
                return Task.FromResult<BookListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeBookDao>>(books)
                );
            });

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.ListBooks,
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        JsonElement[] items = [.. structured.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);

        JsonElement owned = items[0];
        Assert.Equal("key-10", owned.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", owned.GetProperty("name").GetString());
        Assert.True(owned.GetProperty("owned").GetBoolean());
        Assert.EndsWith(
            "/books/key-10/invitation/share%2Fkey%3Fv%3D1",
            owned.GetProperty("sharing").GetProperty("shareUrl").GetString()
        );

        JsonElement shared = items[1];
        Assert.Equal("key-11", shared.GetProperty("bookKey").GetString());
        Assert.False(shared.GetProperty("owned").GetBoolean());
        Assert.True(shared.GetProperty("sharing").GetProperty("enabled").GetBoolean());
        Assert.False(shared.GetProperty("sharing").TryGetProperty("shareUrl", out _));

        Assert.NotNull(capturedArgs);
        Assert.Null(capturedArgs.AfterBookKey);
        Assert.Equal(RecordOrdering.ByIdIncreasing, capturedArgs.ResultOrder);
        Assert.Equal(26, capturedArgs.ResultCount);
    }

    [Fact]
    public async Task ListBooksAsync_WithLimitAndCursor_ReturnsNextPage()
    {
        List<RecipeBookDao> allBooks =
        [
            CreateBook(id: 1),
            CreateBook(id: 2),
            CreateBook(id: 3),
            CreateBook(id: 4),
        ];
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        List<ListRecipeBooksArgs> calls = [];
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
                calls.Add(args);
                long after = args.AfterBookKey ?? 0;
                List<RecipeBookDao> page =
                [
                    .. allBooks.Where(book => book.Id > after).Take(args.ResultCount),
                ];
                return Task.FromResult<BookListResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeBookDao>>(page)
                );
            });
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: ReadScopes,
            usersService: CreateAliceUsersService(),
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

        CallToolResult secondResult = await InvokeWorkflowToolAsync(
            client,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor }
        );

        Assert.Equal("key-2", cursor);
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
        Assert.Equal(2, calls[1].AfterBookKey);
        Assert.Equal(3, calls[1].ResultCount);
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
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.ListBooks,
            new Dictionary<string, object?> { [argumentName] = argumentValue },
            recipeBooksService: recipeBooksService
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
    public async Task GetBookAsync_AccessibleBook_ReturnsBookWithPermissionsAndSharing()
    {
        RecipeBookDao book = CreateBook(
            id: 10,
            ownerUserId: 1,
            name: "Alice's Book",
            shareKey: "share/key?v=1"
        );
        IRecipeBooksService recipeBooksService = CreateGetBookService(book);

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.GetBook,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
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
        Assert.EndsWith(
            "/books/key-10/invitation/share%2Fkey%3Fv%3D1",
            sharing.GetProperty("shareUrl").GetString()
        );
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetBookAsync_SharedBookWithoutSharePermission_OmitsShareUrl()
    {
        RecipeBookDao book = CreateBook(
            id: 11,
            ownerUserId: 99,
            shareKey: "shared-secret",
            mayDelete: false,
            mayShare: false,
            mayManageAccess: false
        );
        IRecipeBooksService recipeBooksService = CreateGetBookService(book);

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.GetBook,
            new { bookKey = "key-11" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.False(structured.GetProperty("owned").GetBoolean());
        JsonElement sharing = structured.GetProperty("sharing");
        Assert.True(sharing.GetProperty("enabled").GetBoolean());
        Assert.False(sharing.TryGetProperty("shareUrl", out _));
    }

    [Fact]
    public async Task GetBookAsync_BehindTrustedProxy_UsesForwardedHeadersForShareUrl()
    {
        IRecipeBooksService recipeBooksService = CreateGetBookService(
            CreateBook(id: 10, ownerUserId: 1, shareKey: "share-key")
        );

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.GetBook,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService,
            trustForwardedHeaders: true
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
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<BookGetResult>(new NotFoundResult()));

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.GetBook,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Theory]
    [InlineData(null, "validation_error", "bookKey")]
    [InlineData(" ", "validation_error", "bookKey")]
    [InlineData("not-a-key", "not_found", null)]
    [InlineData("key--1", "not_found", null)]
    public async Task GetBookAsync_InvalidBookKey_ReturnsExpectedError(
        string? bookKey,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();

        CallToolResult result = await CallToolAsync(
            ReadScopes,
            BooksTools.ToolNames.GetBook,
            new { bookKey },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("Weeknight dinners")]
    [InlineData("")]
    public async Task CreateBookAsync_ValidInput_ReturnsCreatedBookAndSendsArgs(
        string shortDescription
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
                captured = (call.GetArgument<long>(0), call.GetArgument<CreateRecipeBookArgs>(1)!);
                return Task.FromResult<BookCreateResult>(
                    new SuccessResult<RecipeBookDao>(
                        CreateBook(
                            id: 10,
                            name: captured.Value.Args.Name,
                            shortDescription: captured.Value.Args.ShortDescription
                        )
                    )
                );
            });

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.CreateBook,
            new { name = "Alice's Book", shortDescription },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Alice's Book", structured.GetProperty("name").GetString());
        Assert.Equal(shortDescription, structured.GetProperty("shortDescription").GetString());
        Assert.NotNull(captured);
        Assert.Equal(1, captured.Value.UserId);
        Assert.Equal("Alice's Book", captured.Value.Args.Name);
        Assert.Equal(shortDescription, captured.Value.Args.ShortDescription);
    }

    [Fact]
    public async Task CreateBookAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.CreateRecipeBookAsync(
                    A<long>._,
                    A<CreateRecipeBookArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<BookCreateResult>(
                    new ValidationFailureResult(
                        new Dictionary<string, string[]> { ["Name"] = ["Book name is required."] }
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.CreateBook,
            new { name = "Alice's Book", shortDescription = "Weeknight dinners" },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("name", details.GetProperty("field").GetString());
        Assert.Equal("Book name is required.", details.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData(true, "Renamed", false, null, "Renamed", "Book description")]
    [InlineData(false, null, true, "Updated description", "Alice's Book", "Updated description")]
    [InlineData(true, "Renamed", true, "Updated description", "Renamed", "Updated description")]
    [InlineData(true, "Renamed", true, "", "Renamed", "")]
    public async Task UpdateBookAsync_SuppliedFieldsMerged_PreservesOmittedFields(
        bool includeName,
        string? name,
        bool includeShortDescription,
        string? shortDescription,
        string expectedName,
        string expectedShortDescription
    )
    {
        RecipeBookDao current = CreateBook();
        IRecipeBooksService recipeBooksService = CreateUpdateBookService(
            current,
            out Func<UpdateRecipeBookArgs?> getCaptured
        );
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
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

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.UpdateBook,
            arguments,
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(expectedName, GetStructured(result).GetProperty("name").GetString());
        UpdateRecipeBookArgs? captured = getCaptured();
        Assert.NotNull(captured);
        Assert.Equal(expectedName, captured.Name);
        Assert.Equal(expectedShortDescription, captured.ShortDescription);
        Assert.Equal("v1", captured.ConcurrencyTag);
    }

    [Theory]
    [InlineData("no_fields", null, "validation_error", null)]
    [InlineData("name", null, "validation_error", "name")]
    [InlineData("shortDescription", null, "validation_error", "shortDescription")]
    [InlineData("name", "missing_version", "validation_error", "version")]
    [InlineData("name", "invalid_key", "not_found", null)]
    public async Task UpdateBookAsync_InvalidInput_ReturnsValidationBeforeReading(
        string field,
        string? scenario,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["version"] = "v1",
        };
        if (scenario == "no_fields")
        {
            arguments.Remove("version");
            arguments.Remove(field);
        }
        else
        {
            arguments[field] = null;
            if (scenario == "missing_version")
            {
                arguments["version"] = "";
                arguments[field] = "Renamed";
            }
            else if (scenario == "invalid_key")
            {
                arguments["bookKey"] = "not-a-key";
                arguments[field] = "Renamed";
            }
        }

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.UpdateBook,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateBookAsync_ReadOnlyBook_ReturnsForbidden()
    {
        IRecipeBooksService recipeBooksService = CreateUpdateBookService(
            CreateBook(),
            out _,
            respond: (_, _) => new ForbiddenResult()
        );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.UpdateBook,
            new
            {
                bookKey = "key-10",
                version = "v1",
                name = "Renamed",
            },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task UpdateBookAsync_BookDisappearsBeforeUpdate_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() => recipeBooksService.GetRecipeBookAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<BookGetResult>(new NotFoundResult()));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.UpdateBook,
            new
            {
                bookKey = "key-10",
                version = "v1",
                name = "Renamed",
            },
            recipeBooksService: recipeBooksService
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

    [Fact]
    public async Task UpdateBookAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IRecipeBooksService recipeBooksService = CreateUpdateBookService(
            CreateBook(),
            out _,
            respond: (_, _) => new ConflictResult("v2")
        );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.UpdateBook,
            new
            {
                bookKey = "key-10",
                version = "v1",
                name = "Renamed",
            },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("book", details.GetProperty("resource").GetString());
        Assert.Equal("key-10", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task DeleteBookAsync_ValidInput_DeletesBookAndReturnsPlainSuccess()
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
                    call.GetArgument<string>(2)!
                );
                return Task.FromResult<BookDeleteResult>(new EmptySuccessResult());
            });

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.DeleteBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal((10L, 1L, "v1"), captured);
    }

    [Theory]
    [InlineData(null, "v1", "bookKey", "Book key is required.")]
    [InlineData(" ", "v1", "bookKey", "Book key is required.")]
    [InlineData("key-10", null, "version", "Version is required.")]
    [InlineData("key-10", "", "version", "Version is required.")]
    public async Task DeleteBookAsync_InvalidInput_ReturnsValidationWithoutDeleting(
        string? bookKey,
        string? version,
        string expectedField,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.DeleteBook,
            new { bookKey, version },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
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
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    [InlineData("conflict", McpToolException.VersionConflictCode)]
    public async Task DeleteBookAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        BookDeleteResult result = failureKind switch
        {
            "not_found" => new NotFoundResult(),
            "forbidden" => new ForbiddenResult(),
            "conflict" => new ConflictResult("v2"),
            _ => throw new InvalidOperationException(),
        };
        A.CallTo(() =>
                recipeBooksService.QueueRecipeBookDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            WriteScopes,
            BooksTools.ToolNames.DeleteBook,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData(BooksTools.ToolNames.RotateBookShareLink, "Regenerate")]
    [InlineData(BooksTools.ToolNames.DisableBookShareLink, "Clear")]
    public async Task ShareLinkTool_ValidInput_UpdatesShareKeyAndReturnsMappedBook(
        string toolName,
        string expectedKind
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
                BookShareKeyUpdateKind kind = call.GetArgument<BookShareKeyUpdateKind>(3);
                captured = (
                    call.GetArgument<long>(0),
                    call.GetArgument<long>(1),
                    call.GetArgument<string>(2)!,
                    kind
                );
                RecipeBookDao updated = CreateBook(
                    shareKey: kind == BookShareKeyUpdateKind.Regenerate ? "new-key" : ""
                );
                return Task.FromResult<BookUpdateResult>(new SuccessResult<RecipeBookDao>(updated));
            });

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            toolName,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal((10L, 1L, "v1", Enum.Parse<BookShareKeyUpdateKind>(expectedKind)), captured);
        JsonElement sharing = GetStructured(result).GetProperty("sharing");
        if (expectedKind == "Regenerate")
        {
            Assert.True(sharing.GetProperty("enabled").GetBoolean());
            Assert.EndsWith(
                "/books/key-10/invitation/new-key",
                sharing.GetProperty("shareUrl").GetString()
            );
        }
        else
        {
            Assert.False(sharing.GetProperty("enabled").GetBoolean());
            Assert.False(sharing.TryGetProperty("shareUrl", out _));
        }
    }

    [Theory]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "not_found",
        McpToolException.NotFoundCode
    )]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "forbidden",
        McpToolException.ForbiddenCode
    )]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "validation",
        McpToolException.ValidationErrorCode
    )]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "conflict",
        McpToolException.VersionConflictCode
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "not_found",
        McpToolException.NotFoundCode
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "forbidden",
        McpToolException.ForbiddenCode
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "validation",
        McpToolException.ValidationErrorCode
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "conflict",
        McpToolException.VersionConflictCode
    )]
    public async Task ShareLinkTool_ServiceFailure_ReturnsMappedError(
        string toolName,
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        BookUpdateResult result = failureKind switch
        {
            "not_found" => new NotFoundResult(),
            "forbidden" => new ForbiddenResult(),
            "validation" => new ValidationFailureResult(
                new Dictionary<string, string[]> { ["Name"] = ["Book name is invalid."] }
            ),
            "conflict" => new ConflictResult("v2"),
            _ => throw new InvalidOperationException(),
        };
        A.CallTo(() =>
                recipeBooksService.UpdateShareKeyAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<BookShareKeyUpdateKind>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            WriteScopes,
            toolName,
            new { bookKey = "key-10", version = "v1" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "not-a-key",
        "v1",
        McpToolException.NotFoundCode,
        null
    )]
    [InlineData(
        BooksTools.ToolNames.RotateBookShareLink,
        "key-10",
        "",
        McpToolException.ValidationErrorCode,
        "version"
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "not-a-key",
        "v1",
        McpToolException.NotFoundCode,
        null
    )]
    [InlineData(
        BooksTools.ToolNames.DisableBookShareLink,
        "key-10",
        "",
        McpToolException.ValidationErrorCode,
        "version"
    )]
    public async Task ShareLinkTool_InvalidInput_ReturnsErrorWithoutUpdating(
        string toolName,
        string bookKey,
        string version,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            toolName,
            new { bookKey, version },
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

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

    private static RecipeBookDao CreateBook(
        long id = 10,
        long ownerUserId = 1,
        string name = "Alice's Book",
        string shortDescription = "Book description",
        string concurrencyTag = "v1",
        bool mayEdit = true,
        bool mayDelete = true,
        bool mayShare = true,
        bool mayManageAccess = true,
        string shareKey = "",
        Instant? lastModified = null
    ) =>
        new()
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

    private static IRecipeBooksService CreateGetBookService(RecipeBookDao book)
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(A<long>._, A<long>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult<BookGetResult>(new SuccessResult<RecipeBookDao>(book)));
        return recipeBooksService;
    }

    private static IRecipeBooksService CreateUpdateBookService(
        RecipeBookDao current,
        out Func<UpdateRecipeBookArgs?> getCaptured,
        Func<RecipeBookDao, UpdateRecipeBookArgs, BookUpdateResult>? respond = null
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        UpdateRecipeBookArgs? captured = null;
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(current.Id, A<long>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult<BookGetResult>(new SuccessResult<RecipeBookDao>(current)));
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
                captured = call.GetArgument<UpdateRecipeBookArgs>(2);
                BookUpdateResult result = respond is not null
                    ? respond(current, captured!)
                    : new SuccessResult<RecipeBookDao>(
                        CreateBook(
                            id: current.Id,
                            ownerUserId: current.OwningUserId,
                            name: captured!.Name,
                            shortDescription: captured.ShortDescription,
                            concurrencyTag: "v2",
                            mayEdit: current.MayEditBook,
                            mayDelete: current.MayDeleteBook,
                            mayShare: current.MayShareBook,
                            mayManageAccess: current.MayManageAccess,
                            shareKey: current.ShareKey,
                            lastModified: Updated
                        )
                    );
                return Task.FromResult(result);
            });
        getCaptured = () => captured;
        return recipeBooksService;
    }
}
