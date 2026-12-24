using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Accounts;

public sealed class UpdateAccountToolTests
{
    [Fact]
    public async Task UpdateAccountAsync_DomainValidationFailure_ReturnsValidationError()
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
                    }
                )
            );
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > invalid = new ValidationFailureResult(
            new Dictionary<string, string[]> { ["DisplayName"] = ["Display name is required."] }
        );
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(invalid));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("displayName", details.GetProperty("field").GetString());
        Assert.Equal("Display name is required.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UpdateAccountAsync_AmbiguousInferredAccount_ReturnsAmbiguousError()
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
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v2", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.AccountAmbiguousCode);
        JsonElement accounts = GetErrorDetails(result).GetProperty("accounts");
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.Equal("key-1", accounts[0].GetProperty("accountKey").GetString());
        Assert.Equal("Alice", accounts[0].GetProperty("displayName").GetString());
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
    public async Task UpdateAccountAsync_NoInferredAccount_ReturnsRequiredError()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "bob", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "bob");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(result).GetProperty("suggestedTool").GetString()
        );
    }

    [Fact]
    public async Task UpdateAccountAsync_ForeignExplicitAccount_ReturnsNotFoundError()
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?>
            {
                ["account"] = "key-99",
                ["version"] = "v1",
                ["displayName"] = "Bob",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task UpdateAccountAsync_ValidExplicitAccount_ReturnsUpdatedSummary()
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
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > updated = new SuccessResult<UserDao>(
            new()
            {
                Id = 2,
                DisplayName = "Bob",
                ConcurrencyTag = "v3",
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?>
            {
                ["account"] = "key-2",
                ["version"] = "v2",
                ["displayName"] = "Bob",
            }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-2", structured.GetProperty("accountKey").GetString());
        Assert.Equal("Bob", structured.GetProperty("displayName").GetString());
        Assert.Equal("v3", structured.GetProperty("version").GetString());
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    2,
                    "v2",
                    A<UpdateUserArgs>.That.Matches(args => args.DisplayName == "Bob"),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateAccountAsync_ExplicitAccount_UsesAuthorizationCheckWithoutListing()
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
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > updated = new SuccessResult<UserDao>(
            new()
            {
                Id = 2,
                DisplayName = "Bob",
                ConcurrencyTag = "v3",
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?>
            {
                ["account"] = "key-2",
                ["version"] = "v2",
                ["displayName"] = "Bob",
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("key-2", GetStructured(result).GetProperty("accountKey").GetString());
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 2, A<CancellationToken>._)
            )
            .MustHaveHappenedOnceExactly();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateAccountAsync_ConflictWithCurrentTag_ReturnsVersionConflictError()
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
                    }
                )
            );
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("account", details.GetProperty("resource").GetString());
        Assert.Equal("key-1", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => usersService.GetUserAsync(A<long>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task UpdateAccountAsync_WithUsersWriteButWithoutUsersReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }
}
