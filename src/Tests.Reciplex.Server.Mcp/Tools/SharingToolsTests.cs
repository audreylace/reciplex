using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;
using AccessEntryResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookUserPermissionsDao>,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using CheckAccessResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookAccessRequestStatus>,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult
>;
using ListAccessResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.SuccessResult<System.Collections.Generic.List<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookUserPermissionsDao>>,
    Reciplex.Server.Database.Results.ForbiddenResult
>;
using RequestAccessResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.SuccessResult<Reciplex.Server.Database.RecipeBooksDomain.RecipeBookAccessRequestStatus>,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using RevokeAccessResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.EmptySuccessResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ForbiddenResult,
    Reciplex.Server.Database.Results.ConflictResult
>;
using WithdrawAccessResult = Reciplex.Server.Database.Results.DatabaseResultVariant<
    Reciplex.Server.Database.Results.EmptySuccessResult,
    Reciplex.Server.Database.Results.NotFoundResult,
    Reciplex.Server.Database.Results.ValidationFailureResult,
    Reciplex.Server.Database.Results.ConflictResult
>;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class SharingToolsTests
{
    private static readonly string[] RequestReadScopes = [Scopes.ShareRequestsRead];
    private static readonly string[] RequestWriteScopes = [Scopes.ShareRequestsWrite];
    private static readonly string[] ManageScopes = [Scopes.BooksRead, Scopes.BookAccessManage];

    [Theory]
    [InlineData(RequestAccessToRecipeBookStatus.Approved, true, "approved", true)]
    [InlineData(RequestAccessToRecipeBookStatus.Approved, false, "approved", false)]
    [InlineData(RequestAccessToRecipeBookStatus.Pending, false, "pending", null)]
    [InlineData(RequestAccessToRecipeBookStatus.NoRequestInProgress, false, "no_request", null)]
    public async Task CheckBookAccessAsync_ExistingStatus_ReturnsMappedStatus(
        RequestAccessToRecipeBookStatus status,
        bool mayEditBook,
        string expectedStatus,
        bool? expectedMayEdit
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<CheckAccessResult>(
                    new SuccessResult<RecipeBookAccessRequestStatus>(
                        new RecipeBookAccessRequestStatus
                        {
                            BookId = 10,
                            Name = "Book",
                            ShortDescription = "Description",
                            Status = status,
                            MayEditBook = mayEditBook,
                        }
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            RequestReadScopes,
            SharingTools.ToolNames.CheckBookAccess,
            new { bookKey = "key-10", shareKey = "share-key" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Book", structured.GetProperty("name").GetString());
        Assert.Equal("Description", structured.GetProperty("shortDescription").GetString());
        Assert.Equal(expectedStatus, structured.GetProperty("status").GetString());
        if (expectedMayEdit is bool mayEdit)
        {
            Assert.Equal(mayEdit, structured.GetProperty("mayEdit").GetBoolean());
        }
        else
        {
            Assert.False(structured.TryGetProperty("mayEdit", out _));
        }
    }

    [Theory]
    [InlineData("blank_share_key", "key-10", " ", "validation_error", "shareKey")]
    [InlineData("missing_book_key", null, "share-key", "validation_error", "bookKey")]
    [InlineData("invalid_book_key", "not-a-key", "share-key", "not_found", null)]
    [InlineData("unknown_argument", "key-10", "share-key", "validation_error", "extra")]
    public async Task CheckBookAccessAsync_InvalidInput_ReturnsErrorWithoutDomainCall(
        string scenario,
        string? bookKey,
        string? shareKey,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        Dictionary<string, object?> arguments = new() { ["bookKey"] = bookKey };
        if (scenario != "missing_book_key")
        {
            arguments["shareKey"] = shareKey;
        }

        if (scenario == "unknown_argument")
        {
            arguments["extra"] = true;
        }

        CallToolResult result = await CallToolAsync(
            RequestReadScopes,
            SharingTools.ToolNames.CheckBookAccess,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(
                    A<long>._,
                    A<long>._,
                    A<string?>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode, "Book access was not found.")]
    [InlineData(
        "validation",
        McpToolException.ValidationErrorCode,
        "Book owners already have access."
    )]
    public async Task CheckBookAccessAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        CheckAccessResult result =
            failureKind == "not_found"
                ? new NotFoundResult()
                : new ValidationFailureResult(
                    new Dictionary<string, string[]>
                    {
                        ["BookKey"] = ["Book owners already have access."],
                    }
                );
        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(
                    A<long>._,
                    A<long>._,
                    A<string?>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            RequestReadScopes,
            SharingTools.ToolNames.CheckBookAccess,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
        Assert.Equal(
            expectedMessage,
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task RequestBookAccessAsync_PendingResult_ReturnsPendingStatus()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(
                Task.FromResult<RequestAccessResult>(
                    new SuccessResult<RecipeBookAccessRequestStatus>(
                        new RecipeBookAccessRequestStatus
                        {
                            BookId = 10,
                            Name = "Book",
                            ShortDescription = "Description",
                            Status = RequestAccessToRecipeBookStatus.Pending,
                        }
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            RequestWriteScopes,
            SharingTools.ToolNames.RequestBookAccess,
            new { bookKey = "key-10", shareKey = "share-key" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("pending", GetStructured(result).GetProperty("status").GetString());
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData(
        "not_found",
        McpToolException.NotFoundCode,
        "Book or share link was not found.",
        null
    )]
    [InlineData(
        "validation",
        McpToolException.ValidationErrorCode,
        "Owning user may not request access to recipe books they own.",
        "bookKey"
    )]
    [InlineData(
        "conflict",
        McpToolException.InternalErrorCode,
        "An unexpected error occurred.",
        null
    )]
    public async Task RequestBookAccessAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode,
        string expectedMessage,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        RequestAccessResult result = failureKind switch
        {
            "not_found" => new NotFoundResult(),
            "validation" => new ValidationFailureResult(
                new Dictionary<string, string[]>
                {
                    ["userKey"] = ["Owning user may not request access to recipe books they own."],
                }
            ),
            "conflict" => new ConflictResult(),
            _ => throw new InvalidOperationException(),
        };
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            RequestWriteScopes,
            SharingTools.ToolNames.RequestBookAccess,
            new { bookKey = "key-10", shareKey = "share-key" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
        Assert.Equal(
            expectedMessage,
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
        if (expectedField is not null)
        {
            Assert.Equal(
                expectedField,
                GetErrorDetails(toolResult).GetProperty("field").GetString()
            );
        }

        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("empty_share_key", "validation_error", "shareKey")]
    [InlineData("blank_share_key", "validation_error", "shareKey")]
    [InlineData("null_share_key", "validation_error", "shareKey")]
    [InlineData("missing_book_key", "validation_error", "bookKey")]
    public async Task RequestBookAccessAsync_InvalidInput_ReturnsErrorWithoutDomainCall(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        Dictionary<string, object?> arguments = new()
        {
            ["bookKey"] = "key-10",
            ["shareKey"] = "share-key",
        };
        switch (scenario)
        {
            case "empty_share_key":
                arguments["shareKey"] = "";
                break;
            case "blank_share_key":
                arguments["shareKey"] = " ";
                break;
            case "null_share_key":
                arguments["shareKey"] = null;
                break;
            case "missing_book_key":
                arguments["bookKey"] = null;
                break;
            default:
                throw new InvalidOperationException();
        }

        CallToolResult result = await CallToolAsync(
            RequestWriteScopes,
            SharingTools.ToolNames.RequestBookAccess,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_Success_ReturnsWithdrawnResult()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult<WithdrawAccessResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            RequestWriteScopes,
            SharingTools.ToolNames.WithdrawBookAccess,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.True(structured.GetProperty("withdrawn").GetBoolean());
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("validation", McpToolException.ValidationErrorCode)]
    [InlineData("conflict", McpToolException.InternalErrorCode)]
    public async Task WithdrawBookAccessAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        WithdrawAccessResult result = failureKind switch
        {
            "not_found" => new NotFoundResult(),
            "validation" => new ValidationFailureResult(
                new Dictionary<string, string[]> { ["BookKey"] = ["Invalid."] }
            ),
            "conflict" => new ConflictResult(),
            _ => throw new InvalidOperationException(),
        };
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            RequestWriteScopes,
            SharingTools.ToolNames.WithdrawBookAccess,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData(null, 3)]
    [InlineData("pending", 1)]
    [InlineData("approved", 1)]
    [InlineData("denied", 1)]
    public async Task ListBookAccessAsync_Entries_ReturnsFilteredAndMappedEntries(
        string? status,
        int expectedCount
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        List<RecipeBookUserPermissionsDao> entries =
        [
            CreateEntry(101, 21, "Bob", reviewed: false, mayView: false, mayEdit: false),
            CreateEntry(102, 22, "Carol", reviewed: true, mayView: true, mayEdit: true),
            CreateEntry(103, 23, "Dave", reviewed: true, mayView: false, mayEdit: false),
        ];
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(
                Task.FromResult<ListAccessResult>(
                    new SuccessResult<System.Collections.Generic.List<RecipeBookUserPermissionsDao>>(
                        entries
                    )
                )
            );
        Dictionary<string, object?> arguments = new() { ["bookKey"] = "key-10" };
        if (status is not null)
        {
            arguments["status"] = status;
        }

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.ListBookAccess,
            arguments,
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement[] items = [.. GetStructured(result).EnumerateArray()];
        Assert.Equal(expectedCount, items.Length);
        if (status is null)
        {
            Assert.Equal("pending", items[0].GetProperty("status").GetString());
            Assert.Equal("approved", items[1].GetProperty("status").GetString());
            Assert.Equal("key-22", items[1].GetProperty("collaboratorKey").GetString());
            Assert.Equal("Carol", items[1].GetProperty("displayName").GetString());
            Assert.True(items[1].GetProperty("mayEdit").GetBoolean());
            Assert.Equal("denied", items[2].GetProperty("status").GetString());
        }
        else
        {
            Assert.All(items, item => Assert.Equal(status, item.GetProperty("status").GetString()));
        }
    }

    [Theory]
    [InlineData("invalid_status", "validation_error", "status")]
    [InlineData("missing_book_key", "validation_error", "bookKey")]
    [InlineData("invalid_book_key", "not_found", null)]
    [InlineData("removed_limit", "validation_error", "limit")]
    public async Task ListBookAccessAsync_InvalidInput_ReturnsErrorWithoutDomainCall(
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        Dictionary<string, object?> arguments = scenario switch
        {
            "invalid_status" => new() { ["bookKey"] = "key-10", ["status"] = "unknown" },
            "missing_book_key" => new() { ["bookKey"] = null },
            "invalid_book_key" => new() { ["bookKey"] = "not-a-key" },
            "removed_limit" => new() { ["bookKey"] = "key-10", ["limit"] = 10 },
            _ => throw new InvalidOperationException(),
        };

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.ListBookAccess,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        A.CallTo(() =>
                recipeBooksService.ListUsersWithShareAccess(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("not_found", McpToolException.NotFoundCode)]
    [InlineData("forbidden", McpToolException.ForbiddenCode)]
    public async Task ListBookAccessAsync_ServiceFailure_ReturnsMappedError(
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        ListAccessResult result =
            failureKind == "not_found" ? new NotFoundResult() : new ForbiddenResult();
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));

        CallToolResult toolResult = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.ListBookAccess,
            new { bookKey = "key-10" },
            recipeBooksService: recipeBooksService
        );

        AssertError(toolResult, expectedCode);
    }

    [Theory]
    [InlineData("edit", true)]
    [InlineData("view", false)]
    public async Task ApproveBookAccessAsync_ValidPermission_ReturnsUpdatedEntry(
        string permission,
        bool expectedMayEdit
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        bool? capturedMayEdit = null;
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(
                    10,
                    1,
                    21,
                    A<bool>._,
                    A<CancellationToken>._
                )
            )
            .ReturnsLazily(call =>
            {
                capturedMayEdit = call.GetArgument<bool>(3);
                return Task.FromResult<AccessEntryResult>(
                    new SuccessResult<RecipeBookUserPermissionsDao>(
                        CreateEntry(
                            102,
                            21,
                            "Bob",
                            reviewed: true,
                            mayView: true,
                            mayEdit: capturedMayEdit.Value
                        )
                    )
                );
            });

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.ApproveBookAccess,
            new
            {
                bookKey = "key-10",
                collaboratorKey = "key-21",
                permission,
            },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("approved", structured.GetProperty("status").GetString());
        Assert.Equal(expectedMayEdit, structured.GetProperty("mayEdit").GetBoolean());
        Assert.Equal(expectedMayEdit, capturedMayEdit);
    }

    [Fact]
    public async Task DenyBookAccessAsync_ExistingEntry_ReturnsDeniedEntry()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(
                Task.FromResult<AccessEntryResult>(
                    new SuccessResult<RecipeBookUserPermissionsDao>(
                        CreateEntry(102, 21, "Bob", reviewed: true, mayView: false, mayEdit: false)
                    )
                )
            );

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.DenyBookAccess,
            new { bookKey = "key-10", collaboratorKey = "key-21" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("Bob", structured.GetProperty("displayName").GetString());
        Assert.Equal("denied", structured.GetProperty("status").GetString());
        Assert.False(structured.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task RevokeBookAccessAsync_ExistingEntry_ReturnsRevokedResult()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult<RevokeAccessResult>(new EmptySuccessResult()));

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            SharingTools.ToolNames.RevokeBookAccess,
            new { bookKey = "key-10", collaboratorKey = "key-21" },
            recipeBooksService: recipeBooksService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("revoked", structured.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "invalid_permission",
        "validation_error",
        "permission"
    )]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "missing_book_key",
        "validation_error",
        "bookKey"
    )]
    [InlineData(SharingTools.ToolNames.ApproveBookAccess, "invalid_book_key", "not_found", null)]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "invalid_collaborator_key",
        "not_found",
        null
    )]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "unknown_argument",
        "validation_error",
        "extra"
    )]
    [InlineData(
        SharingTools.ToolNames.DenyBookAccess,
        "missing_book_key",
        "validation_error",
        "bookKey"
    )]
    [InlineData(SharingTools.ToolNames.DenyBookAccess, "invalid_book_key", "not_found", null)]
    [InlineData(
        SharingTools.ToolNames.DenyBookAccess,
        "invalid_collaborator_key",
        "not_found",
        null
    )]
    [InlineData(
        SharingTools.ToolNames.DenyBookAccess,
        "unknown_argument",
        "validation_error",
        "extra"
    )]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "missing_book_key",
        "validation_error",
        "bookKey"
    )]
    [InlineData(SharingTools.ToolNames.RevokeBookAccess, "invalid_book_key", "not_found", null)]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "invalid_collaborator_key",
        "not_found",
        null
    )]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "unknown_argument",
        "validation_error",
        "extra"
    )]
    public async Task CollaboratorBookAccess_InvalidInput_ReturnsErrorWithoutDomainCall(
        string toolName,
        string scenario,
        string expectedCode,
        string? expectedField
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        Dictionary<string, object?> arguments =
            toolName == SharingTools.ToolNames.ApproveBookAccess
                ? new()
                {
                    ["bookKey"] = "key-10",
                    ["collaboratorKey"] = "key-21",
                    ["permission"] = "view",
                }
                : new() { ["bookKey"] = "key-10", ["collaboratorKey"] = "key-21" };
        switch (scenario)
        {
            case "invalid_permission":
                arguments["permission"] = "admin";
                break;
            case "missing_book_key":
                arguments["bookKey"] = null;
                break;
            case "invalid_book_key":
                arguments["bookKey"] = "not-a-key";
                break;
            case "invalid_collaborator_key":
                arguments["collaboratorKey"] = "not-a-key";
                break;
            case "unknown_argument":
                arguments["extra"] = true;
                break;
            default:
                throw new InvalidOperationException();
        }

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            toolName,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
        if (expectedField is not null)
        {
            Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        }

        AssertCollaboratorCallNotHappened(recipeBooksService, toolName);
    }

    [Theory]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "not_found",
        McpToolException.NotFoundCode
    )]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "forbidden",
        McpToolException.ForbiddenCode
    )]
    [InlineData(
        SharingTools.ToolNames.ApproveBookAccess,
        "conflict",
        McpToolException.InternalErrorCode
    )]
    [InlineData(SharingTools.ToolNames.DenyBookAccess, "not_found", McpToolException.NotFoundCode)]
    [InlineData(SharingTools.ToolNames.DenyBookAccess, "forbidden", McpToolException.ForbiddenCode)]
    [InlineData(
        SharingTools.ToolNames.DenyBookAccess,
        "conflict",
        McpToolException.InternalErrorCode
    )]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "not_found",
        McpToolException.NotFoundCode
    )]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "forbidden",
        McpToolException.ForbiddenCode
    )]
    [InlineData(
        SharingTools.ToolNames.RevokeBookAccess,
        "conflict",
        McpToolException.InternalErrorCode
    )]
    public async Task CollaboratorBookAccess_ServiceFailure_ReturnsMappedError(
        string toolName,
        string failureKind,
        string expectedCode
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        ConfigureCollaboratorFailure(recipeBooksService, toolName, failureKind);
        Dictionary<string, object?> arguments =
            toolName == SharingTools.ToolNames.ApproveBookAccess
                ? new()
                {
                    ["bookKey"] = "key-10",
                    ["collaboratorKey"] = "key-21",
                    ["permission"] = "view",
                }
                : new() { ["bookKey"] = "key-10", ["collaboratorKey"] = "key-21" };

        CallToolResult result = await CallToolAsync(
            ManageScopes,
            toolName,
            arguments,
            recipeBooksService: recipeBooksService
        );

        AssertError(result, expectedCode);
    }

    private static RecipeBookUserPermissionsDao CreateEntry(
        long id,
        long userId,
        string displayName,
        bool reviewed,
        bool mayView,
        bool mayEdit
    ) =>
        new()
        {
            Id = id,
            UserId = userId,
            BookId = 10,
            UserDisplayName = displayName,
            Reviewed = reviewed,
            MayViewBook = mayView,
            MayEditBook = mayEdit,
            Created = 1_700_000_000,
            ConcurrencyTag = "entry-tag",
        };

    private static void ConfigureCollaboratorFailure(
        IRecipeBooksService recipeBooksService,
        string toolName,
        string failureKind
    )
    {
        if (toolName == SharingTools.ToolNames.ApproveBookAccess)
        {
            AccessEntryResult result = failureKind switch
            {
                "not_found" => new NotFoundResult(),
                "forbidden" => new ForbiddenResult(),
                _ => new ConflictResult(),
            };
            A.CallTo(() =>
                    recipeBooksService.ApproveShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<bool>._,
                        A<CancellationToken>._
                    )
                )
                .Returns(Task.FromResult(result));
        }
        else if (toolName == SharingTools.ToolNames.DenyBookAccess)
        {
            AccessEntryResult result = failureKind switch
            {
                "not_found" => new NotFoundResult(),
                "forbidden" => new ForbiddenResult(),
                _ => new ConflictResult(),
            };
            A.CallTo(() =>
                    recipeBooksService.DenyShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<CancellationToken>._
                    )
                )
                .Returns(Task.FromResult(result));
        }
        else
        {
            RevokeAccessResult result = failureKind switch
            {
                "not_found" => new NotFoundResult(),
                "forbidden" => new ForbiddenResult(),
                _ => new ConflictResult(),
            };
            A.CallTo(() =>
                    recipeBooksService.RevokeShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<CancellationToken>._
                    )
                )
                .Returns(Task.FromResult(result));
        }
    }

    private static void AssertCollaboratorCallNotHappened(
        IRecipeBooksService recipeBooksService,
        string toolName
    )
    {
        if (toolName == SharingTools.ToolNames.ApproveBookAccess)
        {
            A.CallTo(() =>
                    recipeBooksService.ApproveShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<bool>._,
                        A<CancellationToken>._
                    )
                )
                .MustNotHaveHappened();
        }
        else if (toolName == SharingTools.ToolNames.DenyBookAccess)
        {
            A.CallTo(() =>
                    recipeBooksService.DenyShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<CancellationToken>._
                    )
                )
                .MustNotHaveHappened();
        }
        else
        {
            A.CallTo(() =>
                    recipeBooksService.RevokeShareAccessAsync(
                        A<long>._,
                        A<long>._,
                        A<long>._,
                        A<CancellationToken>._
                    )
                )
                .MustNotHaveHappened();
        }
    }
}
