using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Sharing.Tools;

public sealed class SharingToolsTests
{
    [Fact]
    public async Task CheckBookAccessAsync_ApprovedEntry_ReturnsStatusAndMayEdit()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult
        > result = new SuccessResult<RecipeBookAccessRequestStatus>(
            new RecipeBookAccessRequestStatus
            {
                BookId = 10,
                Name = "Book",
                ShortDescription = "Description",
                Status = RequestAccessToRecipeBookStatus.Approved,
                MayEditBook = true,
            }
        );
        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("Book", structured.GetProperty("name").GetString());
        Assert.Equal("Description", structured.GetProperty("shortDescription").GetString());
        Assert.Equal("approved", structured.GetProperty("status").GetString());
        Assert.True(structured.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task CheckBookAccessAsync_PendingEntry_OmitsMayEdit()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult
        > result = new SuccessResult<RecipeBookAccessRequestStatus>(
            new RecipeBookAccessRequestStatus
            {
                BookId = 10,
                Name = "Book",
                ShortDescription = "",
                Status = RequestAccessToRecipeBookStatus.Pending,
            }
        );
        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(10, 1, null, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        Assert.False(GetStructured(toolResult).TryGetProperty("mayEdit", out _));
    }

    [Fact]
    public async Task RequestBookAccessAsync_ConflictThenSuccess_Retries()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > success = new SuccessResult<RecipeBookAccessRequestStatus>(
            new RecipeBookAccessRequestStatus
            {
                BookId = 10,
                Name = "Book",
                ShortDescription = "",
                Status = RequestAccessToRecipeBookStatus.Pending,
            }
        );
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict))
            .Once()
            .Then.Returns(Task.FromResult(success));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        Assert.Equal("pending", GetStructured(toolResult).GetProperty("status").GetString());
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task RequestBookAccessAsync_BlankShareKey_ReturnsValidationWithoutDomainCall()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = " " }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("shareKey", GetErrorDetails(toolResult).GetProperty("field").GetString());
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
    public async Task WithdrawBookAccessAsync_ConflictThenSuccess_RetriesAndReturnsResult()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > success = new EmptySuccessResult();
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(conflict))
            .Once()
            .Then.Returns(Task.FromResult(success));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.True(structured.GetProperty("withdrawn").GetBoolean());
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task ListBookAccessAsync_StatusFilterAndPagination_ReturnsFilteredPage()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new SuccessResult<List<RecipeBookUserPermissionsDao>>([
            CreateEntry(21, "Pending", reviewed: false, mayView: false, mayEdit: false),
            CreateEntry(22, "Approved Edit", reviewed: true, mayView: true, mayEdit: true),
            CreateEntry(23, "Denied", reviewed: true, mayView: false, mayEdit: false),
            CreateEntry(24, "Approved View", reviewed: true, mayView: true, mayEdit: false),
        ]);
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["status"] = "approved",
                ["limit"] = 1,
            }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        JsonElement item = Assert.Single(structured.GetProperty("items").EnumerateArray());
        Assert.Equal("key-22", item.GetProperty("collaboratorKey").GetString());
        Assert.Equal("Approved Edit", item.GetProperty("displayName").GetString());
        Assert.Equal("approved", item.GetProperty("status").GetString());
        Assert.True(item.GetProperty("mayEdit").GetBoolean());
        Assert.Equal("key-22", structured.GetProperty("nextCursor").GetString());

        CallToolResult secondPage = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["status"] = "approved",
                ["limit"] = 1,
                ["cursor"] = "key-22",
            }
        );

        Assert.NotEqual(true, secondPage.IsError);
        JsonElement secondStructured = GetStructured(secondPage);
        JsonElement secondItem = Assert.Single(
            secondStructured.GetProperty("items").EnumerateArray()
        );
        Assert.Equal("key-24", secondItem.GetProperty("collaboratorKey").GetString());
        Assert.False(secondStructured.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task ListBookAccessAsync_WithoutManagePermission_ReturnsForbidden()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new ForbiddenResult();
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task ApproveBookAccessAsync_EditPermission_ReturnsUpdatedEntry()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new SuccessResult<RecipeBookUserPermissionsDao>(
            CreateEntry(21, "Bob", reviewed: true, mayView: true, mayEdit: true)
        );
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(10, 1, 21, true, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "edit",
            }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("approved", structured.GetProperty("status").GetString());
        Assert.True(structured.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task ApproveBookAccessAsync_InvalidPermission_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "admin",
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("permission", GetErrorDetails(toolResult).GetProperty("field").GetString());
    }

    [Fact]
    public async Task DenyBookAccessAsync_ExistingEntry_ReturnsDeniedEntry()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new SuccessResult<RecipeBookUserPermissionsDao>(
            CreateEntry(21, "Bob", reviewed: true, mayView: false, mayEdit: false)
        );
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("denied", structured.GetProperty("status").GetString());
        Assert.False(structured.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task RevokeBookAccessAsync_ExistingEntry_ReturnsRevokedResult()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new EmptySuccessResult();
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("revoked", structured.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ListBookAccessAsync_WithoutBookAccessManageScope_ReturnsUnknownTool()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeAccountToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.UnknownToolCode);
    }

    private static RecipeBookUserPermissionsDao CreateEntry(
        long userId,
        string displayName,
        bool reviewed,
        bool mayView,
        bool mayEdit
    ) =>
        new()
        {
            Id = userId,
            UserId = userId,
            BookId = 10,
            UserDisplayName = displayName,
            Reviewed = reviewed,
            MayViewBook = mayView,
            MayEditBook = mayEdit,
            Created = 1_700_000_000,
            ConcurrencyTag = "entry-tag",
        };
}
