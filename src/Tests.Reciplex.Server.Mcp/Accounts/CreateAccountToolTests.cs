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

public sealed class CreateAccountToolTests
{
    [Fact]
    public async Task CreateAccountAsync_AuthenticatedIdentity_ReturnsCreatedSummary()
    {
        IUsersService usersService = CreateValidatingUsersService(
            out Func<CreateUserArgs?> getCaptured
        );
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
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
    public async Task CreateAccountAsync_BlankDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateValidatingUsersService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = " " }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("displayName", GetErrorDetails(result).GetProperty("field").GetString());
    }

    [Fact]
    public async Task CreateAccountAsync_OversizedDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateValidatingUsersService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = new string('a', 65) }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task CreateAccountAsync_UnknownArgument_ReturnsValidationError()
    {
        IUsersService usersService = CreateValidatingUsersService(out _);
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice", ["account"] = "key-1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal("account", GetErrorDetails(result).GetProperty("field").GetString());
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("displayName", details.GetProperty("field").GetString());
        Assert.Equal("Display name is required.", details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task CreateAccountAsync_WithoutUsersWriteScope_ReturnsUnknownTool()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task CreateAccountAsync_WithUsersWriteButWithoutUsersReadScope_ReturnsUnknownTool()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }
}
