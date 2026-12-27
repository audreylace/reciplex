using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class AccountsToolsTests
{
    private static readonly string[] WriteScopes = [Scopes.UsersRead, Scopes.UsersWrite];

    [Fact]
    public async Task ListMyAccountsAsync_ExistingAccounts_ReturnsVersionedSummaries()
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
                            ConcurrencyTag = "alice-v1",
                        },
                        new()
                        {
                            Id = 2,
                            DisplayName = "Alice Work",
                            ConcurrencyTag = "alice-v2",
                        },
                    }
                )
            );

        CallToolResult result = await CallToolAsync(
            [Scopes.UsersRead],
            AccountsTools.ToolNames.ListMyAccounts,
            usersService: usersService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement[] items = [.. GetStructured(result).EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal("key-1", items[0].GetProperty("accountKey").GetString());
        Assert.Equal("Alice", items[0].GetProperty("displayName").GetString());
        Assert.Equal("alice-v1", items[0].GetProperty("version").GetString());
        Assert.Equal("key-2", items[1].GetProperty("accountKey").GetString());
        Assert.Equal("Alice Work", items[1].GetProperty("displayName").GetString());
        Assert.Equal("alice-v2", items[1].GetProperty("version").GetString());
    }

    [Fact]
    public async Task CreateAccountAsync_AuthenticatedIdentity_ReturnsCreatedSummary()
    {
        IUsersService usersService = CreateValidatingUsersService(
            out Func<CreateUserArgs?> getCaptured
        );

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.CreateAccount,
            new { displayName = "Alice" },
            usersService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-7", structured.GetProperty("accountKey").GetString());
        Assert.Equal("Alice", structured.GetProperty("displayName").GetString());
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        CreateUserArgs? capturedArgs = getCaptured();
        Assert.NotNull(capturedArgs);
        Assert.Equal("Alice", capturedArgs.DisplayName);
        Assert.Equal(Authority, capturedArgs.Authority);
        Assert.Equal("alice", capturedArgs.Subject);
    }

    [Fact]
    public async Task CreateAccountAsync_DomainValidationFailure_ReturnsValidationError()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> invalid =
            new ValidationFailureResult(
                new Dictionary<string, string[]> { ["DisplayName"] = ["Display name is required."] }
            );
        A.CallTo(() => usersService.CreateUserAsync(A<CreateUserArgs>._, A<CancellationToken>._))
            .Returns(Task.FromResult(invalid));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.CreateAccount,
            new { displayName = "Alice" },
            usersService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("displayName", details.GetProperty("field").GetString());
        Assert.Equal("Display name is required.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UpdateAccountAsync_SingleInferredAccount_ReturnsUpdatedSummary()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > updated = new SuccessResult<UserDao>(
            new()
            {
                Id = 1,
                DisplayName = "Bob",
                ConcurrencyTag = "v2",
            }
        );
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(updated));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.UpdateAccount,
            new { version = "v1", displayName = "Bob" },
            usersService
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-1", structured.GetProperty("accountKey").GetString());
        Assert.Equal("Bob", structured.GetProperty("displayName").GetString());
        Assert.Equal("v2", structured.GetProperty("version").GetString());
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    1,
                    "v1",
                    A<UpdateUserArgs>.That.Matches(args => args.DisplayName == "Bob"),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("", "Bob", "version")]
    [InlineData("v1", " ", "displayName")]
    public async Task UpdateAccountAsync_InvalidInput_ReturnsValidationBeforeUpdating(
        string version,
        string displayName,
        string expectedField
    )
    {
        IUsersService usersService = A.Fake<IUsersService>();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.UpdateAccount,
            new { version, displayName },
            usersService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateAccountAsync_UserNotFound_ReturnsNotFoundError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > missing = new UserNotFoundResult(1);
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(missing));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.UpdateAccount,
            new { version = "v1", displayName = "Bob" },
            usersService
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task UpdateAccountAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > conflict = new ConflictResult("v2");
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.UpdateAccount,
            new { version = "v1", displayName = "Bob" },
            usersService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("account", details.GetProperty("resource").GetString());
        Assert.Equal("key-1", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task DeleteAccountAsync_MatchingDisplayName_QueuesDeletion()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> queued =
            new EmptySuccessResult();
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(queued));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.DeleteAccount,
            new { version = "v1", displayName = "Alice" },
            usersService
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() => usersService.QueueUserDeleteAsync(1, "v1", A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DeleteAccountAsync_MismatchedDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateExplicitAccountUsersService();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.DeleteAccount,
            new
            {
                account = "key-2",
                version = "v2",
                displayName = "Alice",
            },
            usersService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("displayName", details.GetProperty("field").GetString());
        Assert.Equal(
            "Account display name does not match the resolved account.",
            details.GetProperty("message").GetString()
        );
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("", "Alice", "version")]
    [InlineData("v1", "", "displayName")]
    public async Task DeleteAccountAsync_InvalidInput_ReturnsValidationBeforeDeleting(
        string version,
        string displayName,
        string expectedField
    )
    {
        IUsersService usersService = CreateAliceUsersService();

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.DeleteAccount,
            new { version, displayName },
            usersService
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(expectedField, GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteAccountAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> conflict =
            new ConflictResult("v2");
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.DeleteAccount,
            new { version = "v1", displayName = "Alice" },
            usersService
        );

        AssertError(result, McpToolException.VersionConflictCode);
        Assert.Equal("v2", GetErrorDetails(result).GetProperty("currentVersion").GetString());
    }

    [Fact]
    public async Task DeleteAccountAsync_AccountNotFound_ReturnsNotFoundError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> missing =
            new UserNotFoundResult(1);
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(missing));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.DeleteAccount,
            new { version = "v1", displayName = "Alice" },
            usersService
        );

        AssertError(result, McpToolException.NotFoundCode);
    }
}
