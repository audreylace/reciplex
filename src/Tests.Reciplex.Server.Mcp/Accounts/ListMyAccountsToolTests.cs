using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Accounts.AccountToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Accounts;

public sealed class ListMyAccountsToolTests
{
    [Fact]
    public async Task ListMyAccountsAsync_ExistingAccounts_ReturnsVersionedSummaries()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        UserDao[] aliceUsers =
        [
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
        ];
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(aliceUsers.ToList()));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient alice = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            alice,
            ListMyAccountsTool.ToolName,
            new Dictionary<string, object?>()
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
    public async Task ListMyAccountsAsync_NoAccounts_ReturnsEmptyList()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "bob", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient bob = await host.ConnectAsync(subject: "bob");

        CallToolResult result = await InvokeAccountToolAsync(
            bob,
            ListMyAccountsTool.ToolName,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Empty(GetStructured(result).EnumerateArray());
    }

    [Fact]
    public async Task ListMyAccountsAsync_WithoutUsersReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListMyAccountsTool.ToolName,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Theory]
    [InlineData("limit")]
    [InlineData("cursor")]
    [InlineData("account")]
    public async Task ListMyAccountsAsync_UnknownArgument_ReturnsValidationError(
        string argumentName
    )
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            ListMyAccountsTool.ToolName,
            new Dictionary<string, object?> { [argumentName] = "unexpected" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(argumentName, GetErrorDetails(result).GetProperty("field").GetString());
    }
}
