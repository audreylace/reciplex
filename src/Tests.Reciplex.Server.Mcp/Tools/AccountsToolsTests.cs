using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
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
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> created =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 7,
                    DisplayName = "Alice",
                    ConcurrencyTag = "v1",
                }
            );
        A.CallTo(() =>
                usersService.CreateUserAsync(A<CreateUserArgs>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(created));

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
    }

    [Fact]
    public async Task UpdateAccountAsync_NoAccounts_ReturnsAccountRequiredError()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));

        CallToolResult result = await CallToolAsync(
            WriteScopes,
            AccountsTools.ToolNames.UpdateAccount,
            new { version = "v1", displayName = "Bob" },
            usersService
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("create_account", details.GetProperty("suggestedTool").GetString());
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
