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

        CallToolResult result = await InvokeWorkflowToolAsync(
            alice,
            AccountsTools.ToolNames.ListMyAccounts,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            bob,
            AccountsTools.ToolNames.ListMyAccounts,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.ListMyAccounts,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.ListMyAccounts,
            new Dictionary<string, object?> { [argumentName] = "unexpected" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        Assert.Equal(argumentName, GetErrorDetails(result).GetProperty("field").GetString());
    }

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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.CreateAccount,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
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
    [InlineData("")]
    [InlineData(null)]
    public async Task UpdateAccountAsync_MissingVersion_ReturnsValidationWithoutResolvingAccount(
        string? version
    )
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = version, ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("version", details.GetProperty("field").GetString());
        Assert.Equal("Version is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(
                    A<string>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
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
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.Equal(
            "Account was not found.",
            GetStructured(result).GetProperty("error").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task UpdateAccountAsync_ConflictWithoutTag_RereadsCurrentVersion()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.VersionConflictCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("account", details.GetProperty("resource").GetString());
        Assert.Equal("key-1", details.GetProperty("key").GetString());
        Assert.Equal("v2", details.GetProperty("currentVersion").GetString());
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateAccountAsync_ConflictWithoutTagAndAccountUnreadable_ReturnsNotFound()
    {
        IUsersService usersService = CreateAliceUsersService();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            ValidationFailureResult,
            UserNotFoundResult,
            ConflictResult
        > conflict = new ConflictResult();
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(conflict));
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult> missing =
            new UserNotFoundResult(1);
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .Returns(Task.FromResult(missing));
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.NotFoundCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
        A.CallTo(() => usersService.GetUserAsync(1, A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData("not-a-key")]
    [InlineData("key--1")]
    public async Task UpdateAccountAsync_InvalidExplicitAccountKey_ReturnsNotFound(string account)
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?>
            {
                ["account"] = account,
                ["version"] = "v1",
                ["displayName"] = "Bob",
            }
        );

        AssertError(result, McpToolException.NotFoundCode);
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.UpdateAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task DeleteAccountAsync_MissingVersion_ReturnsValidationError(string? version)
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?> { ["version"] = version, ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("version", details.GetProperty("field").GetString());
        Assert.Equal("Version is required.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteAccountAsync_MissingDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?> { ["version"] = "v1" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("arguments", details.GetProperty("field").GetString());
        Assert.Equal("Invalid arguments.", details.GetProperty("message").GetString());
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task DeleteAccountAsync_NullOrBlankDisplayName_ReturnsValidationError(
        string? displayName
    )
    {
        IUsersService usersService = CreateAliceUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = displayName }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("displayName", details.GetProperty("field").GetString());
        Assert.Equal(
            "'Display Name' must not be empty.",
            details.GetProperty("message").GetString()
        );
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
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
    public async Task DeleteAccountAsync_ExplicitAccountMismatchedDisplayName_ReturnsValidationError()
    {
        IUsersService usersService = CreateExplicitAliceWorkUsersService();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?>
            {
                ["account"] = "key-2",
                ["version"] = "v2",
                ["displayName"] = "Alice",
            }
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

    [Fact]
    public async Task DeleteAccountAsync_ExplicitAccountMatchingDisplayName_QueuesDeletionForThatAccount()
    {
        IUsersService usersService = CreateExplicitAliceWorkUsersService();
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?>
            {
                ["account"] = "key-2",
                ["version"] = "v2",
                ["displayName"] = "Alice Work",
            }
        );

        Assert.NotEqual(true, result.IsError);
        A.CallTo(() => usersService.QueueUserDeleteAsync(2, "v2", A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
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

        CallToolResult result = await InvokeWorkflowToolAsync(
            client,
            AccountsTools.ToolNames.DeleteAccount,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    private static IUsersService CreateExplicitAliceWorkUsersService()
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
        return usersService;
    }
}
