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

public sealed class DeleteAccountToolTests
{
    [Fact]
    public async Task DeleteAccountAsync_MissingDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task DeleteAccountAsync_MismatchedDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Not Alice" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("displayName", GetErrorDetails(result).GetProperty("field").GetString());
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Null(result.StructuredContent);
        A.CallTo(() => usersService.QueueUserDeleteAsync(1, "v1", A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DeleteAccountAsync_StaleVersion_ReturnsVersionConflictError()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> conflict =
            new ConflictResult();
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(conflict));
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> current =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 1,
                    DisplayName = "Alice",
                    ConcurrencyTag = "v2",
                }
            );
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .Returns(Task.FromResult(current));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task DeleteAccountAsync_WithUsersWriteButWithoutUsersReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }
}
