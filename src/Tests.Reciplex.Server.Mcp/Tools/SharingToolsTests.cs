using System.Reflection;
using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class SharingToolsTests
{
    public static TheoryData<string, string[]> SharingToolScopes =>
        new()
        {
            { nameof(SharingTools.CheckBookAccessAsync), [Scopes.ShareRequestsRead] },
            { nameof(SharingTools.RequestBookAccessAsync), [Scopes.ShareRequestsWrite] },
            { nameof(SharingTools.WithdrawBookAccessAsync), [Scopes.ShareRequestsWrite] },
            {
                nameof(SharingTools.ListBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage]
            },
            {
                nameof(SharingTools.ApproveBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage]
            },
            {
                nameof(SharingTools.DenyBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage]
            },
            {
                nameof(SharingTools.RevokeBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage]
            },
        };

    [Theory]
    [MemberData(nameof(SharingToolScopes))]
    public void SharingToolMethod_RequiresExpectedScopes(string methodName, string[] expectedScopes)
    {
        MethodInfo method = typeof(SharingTools).GetMethod(methodName)!;

        string[] actualScopes =
        [
            .. method
                .GetCustomAttributes<RequireMcpScopeAttribute>(inherit: true)
                .SelectMany(attribute => attribute.Scopes),
        ];

        Assert.Equal(expectedScopes, actualScopes);
        McpToolCategoryAttribute category = Assert.Single(
            method.GetCustomAttributes<McpToolCategoryAttribute>(inherit: true)
        );
        Assert.Equal(McpToolCategories.Sharing, category.Category);
    }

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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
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
        A.CallTo(() =>
                recipeBooksService.GetShareAccessStatusAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CheckBookAccessAsync_PendingEntry_ReturnsPendingWithoutMayEdit()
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("pending", structured.GetProperty("status").GetString());
        Assert.False(structured.TryGetProperty("mayEdit", out _));
    }

    [Fact]
    public async Task CheckBookAccessAsync_NoRequestEntry_ReturnsNoRequestWithoutMayEdit()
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
                Status = RequestAccessToRecipeBookStatus.NoRequestInProgress,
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("no_request", structured.GetProperty("status").GetString());
        Assert.False(structured.TryGetProperty("mayEdit", out _));
    }

    [Fact]
    public async Task CheckBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult
        > result = new NotFoundResult();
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            "Book access was not found.",
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task CheckBookAccessAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult
        > result = new ValidationFailureResult(
            new Dictionary<string, string[]> { ["BookKey"] = ["Book owners already have access."] }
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal(
            "Book owners already have access.",
            details.GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task CheckBookAccessAsync_BlankShareKey_ReturnsValidationWithoutDomainCall()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = " " }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("shareKey", GetErrorDetails(toolResult).GetProperty("field").GetString());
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
    [InlineData(" ")]
    [InlineData(null)]
    public async Task CheckBookAccessAsync_MissingBookKey_ReturnsValidation(string? bookKey)
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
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

    [Fact]
    public async Task CheckBookAccessAsync_InvalidBookKey_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "not-a-key" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task CheckBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.CheckBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["extra"] = true }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
    }

    [Fact]
    public async Task RequestBookAccessAsync_PendingResult_ReturnsPendingStatus()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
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
                ShortDescription = "Description",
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
            .Returns(Task.FromResult(success));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        Assert.Equal("pending", GetStructured(toolResult).GetProperty("status").GetString());
    }

    [Fact]
    public async Task RequestBookAccessAsync_Conflict_ReturnsInternalErrorWithoutRetrying()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        AssertError(toolResult, McpToolException.InternalErrorCode);
        Assert.DoesNotContain(
            "conflict",
            GetStructured(toolResult).GetRawText(),
            StringComparison.OrdinalIgnoreCase
        );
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

    [Fact]
    public async Task RequestBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > result = new NotFoundResult();
        A.CallTo(() =>
                recipeBooksService.RequestShareAccessAsync(
                    10,
                    1,
                    "share-key",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            "Book or share link was not found.",
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task RequestBookAccessAsync_OwnerValidationFailure_MapsUserKeyToBookKey()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookAccessRequestStatus>,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > result = new ValidationFailureResult(
            new Dictionary<string, string[]>
            {
                ["userKey"] = ["Owning user may not request access to recipe books they own."],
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
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = "share-key" }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal(
            "Owning user may not request access to recipe books they own.",
            details.GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task RequestBookAccessAsync_MissingShareKey_ReturnsValidationWithoutDomainCall(
        string? shareKey
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["shareKey"] = shareKey }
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

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task RequestBookAccessAsync_MissingBookKey_ReturnsValidationWithoutDomainCall(
        string? bookKey
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = bookKey, ["shareKey"] = "share-key" }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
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
    public async Task RequestBookAccessAsync_InvalidBookKey_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-", ["shareKey"] = "share-key" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task RequestBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RequestBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["shareKey"] = "share-key",
                ["extra"] = true,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_Success_ReturnsWithdrawnResult()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > success = new EmptySuccessResult();
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(success));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal("key-10", structured.GetProperty("bookKey").GetString());
        Assert.True(structured.GetProperty("withdrawn").GetBoolean());
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_Conflict_ReturnsInternalErrorWithoutRetrying()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.InternalErrorCode);
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > result = new NotFoundResult();
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            "Book access was not found.",
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_OwnerValidationFailure_MapsUserKeyToBookKey()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        > result = new ValidationFailureResult(
            new Dictionary<string, string[]>
            {
                ["userKey"] = ["Owning user may not withdraw access to their own book."],
            }
        );
        A.CallTo(() => recipeBooksService.WithdrawShareAccessAsync(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal(
            "Owning user may not withdraw access to their own book.",
            details.GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task WithdrawBookAccessAsync_MissingBookKey_ReturnsValidationWithoutDomainCall(
        string? bookKey
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.WithdrawShareAccessAsync(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_InvalidBookKey_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "not-a-key" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task WithdrawBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.WithdrawBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["extra"] = true }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
    }

    [Fact]
    public async Task ListBookAccessAsync_MixedEntries_ReturnsDirectListWithDerivedStatuses()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new SuccessResult<List<RecipeBookUserPermissionsDao>>([
            CreateEntry(101, 21, "Pending", reviewed: false, mayView: false, mayEdit: false),
            CreateEntry(102, 22, "Approved Edit", reviewed: true, mayView: true, mayEdit: true),
            CreateEntry(103, 23, "Approved View", reviewed: true, mayView: true, mayEdit: false),
            CreateEntry(104, 24, "Denied", reviewed: true, mayView: false, mayEdit: false),
        ]);
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal(JsonValueKind.Array, structured.ValueKind);
        JsonElement[] entries = [.. structured.EnumerateArray()];
        Assert.Equal(4, entries.Length);
        Assert.Equal(
            ["key-21", "key-22", "key-23", "key-24"],
            entries.Select(entry => entry.GetProperty("collaboratorKey").GetString()!).ToArray()
        );
        Assert.Equal(
            ["pending", "approved", "approved", "denied"],
            entries.Select(entry => entry.GetProperty("status").GetString()!).ToArray()
        );
        Assert.Equal(
            [false, true, false, false],
            entries.Select(entry => entry.GetProperty("mayEdit").GetBoolean()).ToArray()
        );
        Assert.Equal(
            ["Pending", "Approved Edit", "Approved View", "Denied"],
            entries.Select(entry => entry.GetProperty("displayName").GetString()!).ToArray()
        );
    }

    [Fact]
    public async Task ListBookAccessAsync_StatusFilter_ReturnsMatchingEntriesDirectly()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new SuccessResult<List<RecipeBookUserPermissionsDao>>([
            CreateEntry(101, 21, "Pending", reviewed: false, mayView: false, mayEdit: false),
            CreateEntry(102, 22, "Approved Edit", reviewed: true, mayView: true, mayEdit: true),
            CreateEntry(103, 23, "Approved View", reviewed: true, mayView: true, mayEdit: false),
        ]);
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["status"] = "approved" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        JsonElement structured = GetStructured(toolResult);
        Assert.Equal(JsonValueKind.Array, structured.ValueKind);
        JsonElement[] entries = [.. structured.EnumerateArray()];
        Assert.Equal(
            ["key-22", "key-23"],
            entries.Select(entry => entry.GetProperty("collaboratorKey").GetString()!).ToArray()
        );
        Assert.True(entries[0].GetProperty("mayEdit").GetBoolean());
        Assert.False(entries[1].GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task ListBookAccessAsync_InvalidStatus_ReturnsValidationWithoutDomainCall()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["status"] = "revoked" }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("status", details.GetProperty("field").GetString());
        Assert.Equal(
            "Status must be pending, approved, or denied.",
            details.GetProperty("message").GetString()
        );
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
    [InlineData("limit")]
    [InlineData("cursor")]
    public async Task ListBookAccessAsync_RemovedPagingArgument_ReturnsValidationWithoutDomainCall(
        string argumentName
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                [argumentName] = "unexpected",
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal(argumentName, GetErrorDetails(toolResult).GetProperty("field").GetString());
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
    [InlineData(" ")]
    [InlineData(null)]
    public async Task ListBookAccessAsync_MissingBookKey_ReturnsValidationWithoutDomainCall(
        string? bookKey
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = bookKey }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal("bookKey", details.GetProperty("field").GetString());
        Assert.Equal("Book key is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                recipeBooksService.ListUsersWithShareAccess(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBookAccessAsync_InvalidBookKey_ReturnsNotFoundWithoutDomainCall()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "not-a-key" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        A.CallTo(() =>
                recipeBooksService.ListUsersWithShareAccess(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBookAccessAsync_MissingBook_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new NotFoundResult();
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 1, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            "Book was not found.",
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10" }
        );

        AssertError(toolResult, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task ListBookAccessAsync_ExplicitAccount_ListsThatAccountBookAccess()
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
        DatabaseResultVariant<
            NotFoundResult,
            SuccessResult<List<RecipeBookUserPermissionsDao>>,
            ForbiddenResult
        > result = new SuccessResult<List<RecipeBookUserPermissionsDao>>([]);
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 2, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: usersService,
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["account"] = "key-2" }
        );

        Assert.NotEqual(true, toolResult.IsError);
        Assert.Empty(GetStructured(toolResult).EnumerateArray());
        A.CallTo(() => recipeBooksService.ListUsersWithShareAccess(10, 2, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task ListBookAccessAsync_UnknownArgument_ReturnsValidationWithoutDomainCall()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ListBookAccess,
            new Dictionary<string, object?> { ["bookKey"] = "key-10", ["extra"] = true }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
        A.CallTo(() =>
                recipeBooksService.ListUsersWithShareAccess(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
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
            CreateEntry(102, 21, "Bob", reviewed: true, mayView: true, mayEdit: true)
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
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
    public async Task ApproveBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new NotFoundResult();
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(10, 1, 21, false, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "view",
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            "Access entry was not found.",
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task ApproveBookAccessAsync_Forbidden_ReturnsForbidden()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new ForbiddenResult();
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(10, 1, 21, false, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "view",
            }
        );

        AssertError(toolResult, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task ApproveBookAccessAsync_Conflict_ReturnsInternalErrorWithoutRetrying()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(10, 1, 21, false, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "view",
            }
        );

        AssertError(toolResult, McpToolException.InternalErrorCode);
        A.CallTo(() =>
                recipeBooksService.ApproveShareAccessAsync(10, 1, 21, false, A<CancellationToken>._)
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("key-10", "not-a-key", "Access entry was not found.")]
    [InlineData("not-a-key", "key-21", "Book was not found.")]
    public async Task ApproveBookAccessAsync_InvalidKey_ReturnsNotFound(
        string bookKey,
        string collaboratorKey,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
                ["permission"] = "view",
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            expectedMessage,
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(null, "key-21", "bookKey", "Book key is required.")]
    [InlineData(" ", "key-21", "bookKey", "Book key is required.")]
    [InlineData("key-10", null, "collaboratorKey", "Collaborator key is required.")]
    [InlineData("key-10", " ", "collaboratorKey", "Collaborator key is required.")]
    public async Task ApproveBookAccessAsync_MissingKey_ReturnsValidationWithoutDomainCall(
        string? bookKey,
        string? collaboratorKey,
        string expectedField,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
                ["permission"] = "view",
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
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

    [Fact]
    public async Task ApproveBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.ApproveBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["permission"] = "view",
                ["extra"] = true,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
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
            CreateEntry(102, 21, "Bob", reviewed: true, mayView: false, mayEdit: false)
        );
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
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
        Assert.Equal("key-21", structured.GetProperty("collaboratorKey").GetString());
        Assert.Equal("Bob", structured.GetProperty("displayName").GetString());
        Assert.Equal("denied", structured.GetProperty("status").GetString());
        Assert.False(structured.GetProperty("mayEdit").GetBoolean());
    }

    [Fact]
    public async Task DenyBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new NotFoundResult();
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DenyBookAccessAsync_Forbidden_ReturnsForbidden()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new ForbiddenResult();
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task DenyBookAccessAsync_Conflict_ReturnsInternalErrorWithoutRetrying()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            SuccessResult<RecipeBookUserPermissionsDao>,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.InternalErrorCode);
        A.CallTo(() => recipeBooksService.DenyShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("key-10", "not-a-key", "Access entry was not found.")]
    [InlineData("not-a-key", "key-21", "Book was not found.")]
    public async Task DenyBookAccessAsync_InvalidKey_ReturnsNotFound(
        string bookKey,
        string collaboratorKey,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            expectedMessage,
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(null, "key-21", "bookKey", "Book key is required.")]
    [InlineData(" ", "key-21", "bookKey", "Book key is required.")]
    [InlineData("key-10", null, "collaboratorKey", "Collaborator key is required.")]
    [InlineData("key-10", " ", "collaboratorKey", "Collaborator key is required.")]
    public async Task DenyBookAccessAsync_MissingKey_ReturnsValidationWithoutDomainCall(
        string? bookKey,
        string? collaboratorKey,
        string expectedField,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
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

    [Fact]
    public async Task DenyBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.DenyBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["extra"] = true,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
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

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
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
    public async Task RevokeBookAccessAsync_NotFound_ReturnsNotFound()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new NotFoundResult();
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task RevokeBookAccessAsync_Forbidden_ReturnsForbidden()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > result = new ForbiddenResult();
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(result));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.ForbiddenCode);
    }

    [Fact]
    public async Task RevokeBookAccessAsync_Conflict_ReturnsInternalErrorWithoutRetrying()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            NotFoundResult,
            ForbiddenResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .Returns(Task.FromResult(conflict));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
            }
        );

        AssertError(toolResult, McpToolException.InternalErrorCode);
        A.CallTo(() => recipeBooksService.RevokeShareAccessAsync(10, 1, 21, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("key-10", "not-a-key", "Access entry was not found.")]
    [InlineData("not-a-key", "key-21", "Book was not found.")]
    public async Task RevokeBookAccessAsync_InvalidKey_ReturnsNotFound(
        string bookKey,
        string collaboratorKey,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
            }
        );

        AssertError(toolResult, McpToolException.NotFoundCode);
        Assert.Equal(
            expectedMessage,
            GetStructured(toolResult).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(null, "key-21", "bookKey", "Book key is required.")]
    [InlineData(" ", "key-21", "bookKey", "Book key is required.")]
    [InlineData("key-10", null, "collaboratorKey", "Collaborator key is required.")]
    [InlineData("key-10", " ", "collaboratorKey", "Collaborator key is required.")]
    public async Task RevokeBookAccessAsync_MissingKey_ReturnsValidationWithoutDomainCall(
        string? bookKey,
        string? collaboratorKey,
        string expectedField,
        string expectedMessage
    )
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = bookKey,
                ["collaboratorKey"] = collaboratorKey,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(toolResult);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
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

    [Fact]
    public async Task RevokeBookAccessAsync_UnknownArgument_ReturnsValidation()
    {
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage],
            usersService: CreateAliceUsersService(),
            recipeBooksService: recipeBooksService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult toolResult = await InvokeWorkflowToolAsync(
            client,
            SharingTools.ToolNames.RevokeBookAccess,
            new Dictionary<string, object?>
            {
                ["bookKey"] = "key-10",
                ["collaboratorKey"] = "key-21",
                ["extra"] = true,
            }
        );

        AssertError(toolResult, McpToolException.ValidationErrorCode);
        Assert.Equal("extra", GetErrorDetails(toolResult).GetProperty("field").GetString());
    }

    [Fact]
    public async Task SharingVisibility_WithBooksReadOnly_HidesAndRejectsAllSharingTools()
    {
        string[] allSharingTools =
        [
            SharingTools.ToolNames.CheckBookAccess,
            SharingTools.ToolNames.RequestBookAccess,
            SharingTools.ToolNames.WithdrawBookAccess,
            SharingTools.ToolNames.ListBookAccess,
            SharingTools.ToolNames.ApproveBookAccess,
            SharingTools.ToolNames.DenyBookAccess,
            SharingTools.ToolNames.RevokeBookAccess,
        ];

        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Empty(await GetSharingToolNamesAsync(client));
        foreach (string toolName in allSharingTools)
        {
            CallToolResult getResult = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            AssertError(getResult, McpToolException.UnknownToolCode);

            CallToolResult invokeResult = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.InvokeTool,
                new Dictionary<string, object?>
                {
                    ["name"] = toolName,
                    ["arguments"] = new Dictionary<string, object?>(),
                }
            );
            AssertError(invokeResult, McpToolException.UnknownToolCode);
        }
    }

    [Fact]
    public async Task SharingVisibility_WithShareRequestsRead_ExposesOnlyCheck()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsRead]
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Equal(
            [SharingTools.ToolNames.CheckBookAccess],
            await GetSharingToolNamesAsync(client)
        );
        CallToolResult visible = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = SharingTools.ToolNames.CheckBookAccess }
        );
        Assert.NotEqual(true, visible.IsError);

        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.RequestBookAccess,
                SharingTools.ToolNames.WithdrawBookAccess,
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
            }
        )
        {
            CallToolResult hidden = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            AssertError(hidden, McpToolException.UnknownToolCode);
        }
    }

    [Fact]
    public async Task SharingVisibility_WithShareRequestsWrite_ExposesRequestAndWithdrawOnly()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.ShareRequestsWrite]
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Equal(
            [SharingTools.ToolNames.RequestBookAccess, SharingTools.ToolNames.WithdrawBookAccess],
            await GetSharingToolNamesAsync(client)
        );
        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.RequestBookAccess,
                SharingTools.ToolNames.WithdrawBookAccess,
            }
        )
        {
            CallToolResult visible = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            Assert.NotEqual(true, visible.IsError);
        }

        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.CheckBookAccess,
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
            }
        )
        {
            CallToolResult hidden = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            AssertError(hidden, McpToolException.UnknownToolCode);
        }
    }

    [Fact]
    public async Task SharingVisibility_WithBookAccessManageOnly_HidesAllSharingTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BookAccessManage]
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Empty(await GetSharingToolNamesAsync(client));
        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
            }
        )
        {
            CallToolResult hidden = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            AssertError(hidden, McpToolException.UnknownToolCode);
        }
    }

    [Fact]
    public async Task SharingVisibility_WithBooksReadAndBookAccessManage_ExposesOwnerSharingTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BookAccessManage]
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Equal(
            [
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
            ],
            await GetSharingToolNamesAsync(client)
        );
        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
            }
        )
        {
            CallToolResult visible = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            Assert.NotEqual(true, visible.IsError);
        }

        foreach (
            string toolName in new[]
            {
                SharingTools.ToolNames.CheckBookAccess,
                SharingTools.ToolNames.RequestBookAccess,
                SharingTools.ToolNames.WithdrawBookAccess,
            }
        )
        {
            CallToolResult hidden = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.GetTool,
                new Dictionary<string, object?> { ["name"] = toolName }
            );
            AssertError(hidden, McpToolException.UnknownToolCode);
        }
    }

    [Fact]
    public async Task SharingVisibility_WithAllScopes_ExposesAllSharingTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes:
            [
                Scopes.BooksRead,
                Scopes.BookAccessManage,
                Scopes.ShareRequestsRead,
                Scopes.ShareRequestsWrite,
            ]
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        Assert.Equal(
            [
                SharingTools.ToolNames.ApproveBookAccess,
                SharingTools.ToolNames.CheckBookAccess,
                SharingTools.ToolNames.DenyBookAccess,
                SharingTools.ToolNames.ListBookAccess,
                SharingTools.ToolNames.RequestBookAccess,
                SharingTools.ToolNames.RevokeBookAccess,
                SharingTools.ToolNames.WithdrawBookAccess,
            ],
            await GetSharingToolNamesAsync(client)
        );
    }

    private static async Task<string[]> GetSharingToolNamesAsync(McpTestClient client)
    {
        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?>
            {
                ["category"] = McpToolCategories.Sharing,
                ["limit"] = 50,
            }
        );
        Assert.NotEqual(true, result.IsError);
        return
        [
            .. GetStructured(result)
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString()!),
        ];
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
}
