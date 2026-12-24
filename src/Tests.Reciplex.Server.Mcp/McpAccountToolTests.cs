using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpAccountToolTests
{
    private const string Authority = "https://issuer.test";

    [Fact]
    public async Task ListMyAccounts_ReturnsVersionedSummariesAndEmptyLists()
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
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "bob", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));

        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient alice = await host.ConnectAsync(subject: "alice");

        CallToolResult result = await InvokeAccountToolAsync(
            alice,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement[] items = [.. structured.EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal("key-1", items[0].GetProperty("accountKey").GetString());
        Assert.Equal("Alice", items[0].GetProperty("displayName").GetString());
        Assert.Equal("alice-v1", items[0].GetProperty("version").GetString());
        Assert.Equal("key-2", items[1].GetProperty("accountKey").GetString());
        Assert.Equal("Alice Work", items[1].GetProperty("displayName").GetString());
        Assert.Equal("alice-v2", items[1].GetProperty("version").GetString());

        await using McpTestClient bob = await host.ConnectAsync(subject: "bob");
        CallToolResult emptyResult = await InvokeAccountToolAsync(
            bob,
            new Dictionary<string, object?>()
        );

        Assert.NotEqual(true, emptyResult.IsError);
        JsonElement emptyStructured = GetStructured(emptyResult);
        Assert.Empty(emptyStructured.EnumerateArray());
    }

    [Fact]
    public async Task ListMyAccounts_IsGatewayVisibleOnlyWithUsersReadScope()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost hiddenHost = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            usersService: usersService
        );
        await using McpTestClient hiddenClient = await hiddenHost.ConnectAsync();

        CallToolResult hiddenList = await CallGatewayAsync(hiddenClient, ListToolsTool.ToolName);
        Assert.DoesNotContain(
            "list_my_accounts",
            GetStructured(hiddenList)
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString())
        );

        CallToolResult hiddenDescriptor = await CallGatewayAsync(
            hiddenClient,
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = "list_my_accounts" }
        );
        AssertError(hiddenDescriptor, McpToolException.UnknownToolCode);

        CallToolResult hiddenInvoke = await InvokeAccountToolAsync(
            hiddenClient,
            new Dictionary<string, object?>()
        );
        AssertError(hiddenInvoke, McpToolException.UnknownToolCode);

        await using McpTestHost visibleHost = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient visibleClient = await visibleHost.ConnectAsync();

        CallToolResult visibleList = await CallGatewayAsync(visibleClient, ListToolsTool.ToolName);
        JsonElement listedAccountTool = Assert.Single(
            visibleList.StructuredContent!.Value.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "list_my_accounts"
        );
        Assert.Equal(
            "List local accounts belonging to the authenticated identity, with versions. Accounts are returned oldest first; an empty list means no local account exists yet.",
            listedAccountTool.GetProperty("summary").GetString()
        );

        CallToolResult descriptorResult = await CallGatewayAsync(
            visibleClient,
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = "list_my_accounts" }
        );
        Assert.NotEqual(true, descriptorResult.IsError);
        JsonElement descriptor = GetStructured(descriptorResult);
        Assert.Equal("list_my_accounts", descriptor.GetProperty("name").GetString());
        Assert.Equal("accounts", descriptor.GetProperty("category").GetString());
        Assert.Contains(
            "List local accounts",
            descriptor.GetProperty("description").GetString(),
            StringComparison.Ordinal
        );
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());
        Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());

        JsonElement inputSchema = descriptor.GetProperty("inputSchema");
        JsonElement properties = inputSchema.GetProperty("properties");
        Assert.Empty(properties.EnumerateObject());

        JsonElement outputSchema = descriptor.GetProperty("outputSchema");
        Assert.Equal("array", outputSchema.GetProperty("type").GetString());
        JsonElement itemSchema = outputSchema.GetProperty("items");
        Assert.Equal(
            ["accountKey", "displayName", "version"],
            itemSchema.GetProperty("required").EnumerateArray().Select(item => item.GetString())
        );
    }

    [Fact]
    public async Task ListMyAccounts_RejectsUnknownArguments()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult limitArgument = await InvokeAccountToolAsync(
            client,
            new Dictionary<string, object?> { ["limit"] = 25 }
        );
        AssertError(limitArgument, McpToolException.ValidationErrorCode);
        Assert.Equal(
            "limit",
            GetStructured(limitArgument)
                .GetProperty("error")
                .GetProperty("details")
                .GetProperty("field")
                .GetString()
        );

        CallToolResult cursorArgument = await InvokeAccountToolAsync(
            client,
            new Dictionary<string, object?> { ["cursor"] = "opaque" }
        );
        AssertError(cursorArgument, McpToolException.ValidationErrorCode);

        CallToolResult accountArgument = await InvokeAccountToolAsync(
            client,
            new Dictionary<string, object?> { ["account"] = "key-1" }
        );
        AssertError(accountArgument, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task CreateAccount_CreatesForAuthenticatedIdentityAndValidatesInput()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        CreateUserArgs? capturedArgs = null;
        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> created =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 7,
                    DisplayName = "Alice",
                    ConcurrencyTag = "v1",
                }
            );
        A.CallTo(() => usersService.CreateUserAsync(A<CreateUserArgs>._, A<CancellationToken>._))
            .ReturnsLazily(call =>
            {
                CreateUserArgs captured = call.GetArgument<CreateUserArgs>(0)!;
                capturedArgs = captured;
                ValidationResult validation = new CreateUserArgsValidator().Validate(captured);
                return Task.FromResult<
                    DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult>
                >(
                    validation.IsValid
                        ? created
                        : new ValidationFailureResult(validation.ToDictionary())
                );
            });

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

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("key-7", structured.GetProperty("accountKey").GetString());
        Assert.Equal("Alice", structured.GetProperty("displayName").GetString());
        Assert.Equal("v1", structured.GetProperty("version").GetString());
        Assert.NotNull(capturedArgs);
        Assert.Equal("Alice", capturedArgs.DisplayName);
        Assert.Equal(Authority, capturedArgs.Authority);
        Assert.Equal("alice", capturedArgs.Subject);

        CallToolResult blank = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = " " }
        );
        AssertError(blank, McpToolException.ValidationErrorCode);
        Assert.Equal("displayName", GetErrorDetails(blank).GetProperty("field").GetString());

        CallToolResult oversized = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = new string('a', 65) }
        );
        AssertError(oversized, McpToolException.ValidationErrorCode);

        CallToolResult unknown = await InvokeAccountToolAsync(
            client,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice", ["account"] = "key-1" }
        );
        AssertError(unknown, McpToolException.ValidationErrorCode);
        Assert.Equal("account", GetErrorDetails(unknown).GetProperty("field").GetString());
    }

    [Fact]
    public async Task CreateAccount_MapsDomainValidationFailure()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> invalid =
            new ValidationFailureResult(
                new Dictionary<string, string[]> { ["DisplayName"] = ["Display name is required."] }
            );
        A.CallTo(() => usersService.CreateUserAsync(A<CreateUserArgs>._, A<CancellationToken>._))
            .Returns(Task.FromResult(invalid));

        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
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
    public async Task UpdateAccount_MapsDomainValidationFailure()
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
            scopes: [Scopes.UsersWrite],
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
    public async Task UpdateAccount_ResolvesAccountsAndUpdatesUnderVersion()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        List<UserDao> aliceUsers =
        [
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
        ];
        List<UserDao> bobUsers = [];
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(aliceUsers));
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "bob", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(bobUsers));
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
            UserNotFoundResult,
            ForbiddenResult
        > forbidden = new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 99, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(forbidden));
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
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient alice = await host.ConnectAsync(subject: "alice");
        await using McpTestClient bob = await host.ConnectAsync(subject: "bob");

        CallToolResult ambiguous = await InvokeAccountToolAsync(
            alice,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v2", ["displayName"] = "Bob" }
        );
        AssertError(ambiguous, McpToolException.AccountAmbiguousCode);
        JsonElement ambiguousAccounts = GetErrorDetails(ambiguous).GetProperty("accounts");
        Assert.Equal(2, ambiguousAccounts.GetArrayLength());
        Assert.Equal("key-1", ambiguousAccounts[0].GetProperty("accountKey").GetString());
        Assert.Equal("Alice", ambiguousAccounts[0].GetProperty("displayName").GetString());
        A.CallTo(() =>
                usersService.UpdateUserAsync(
                    A<long>._,
                    A<string>._,
                    A<UpdateUserArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();

        CallToolResult required = await InvokeAccountToolAsync(
            bob,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Bob" }
        );
        AssertError(required, McpToolException.AccountRequiredCode);
        Assert.Equal(
            "create_account",
            GetErrorDetails(required).GetProperty("suggestedTool").GetString()
        );

        CallToolResult foreignResult = await InvokeAccountToolAsync(
            alice,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?>
            {
                ["account"] = "key-99",
                ["version"] = "v1",
                ["displayName"] = "Bob",
            }
        );
        AssertError(foreignResult, McpToolException.NotFoundCode);

        CallToolResult success = await InvokeAccountToolAsync(
            alice,
            UpdateAccountTool.ToolName,
            new Dictionary<string, object?>
            {
                ["account"] = "key-2",
                ["version"] = "v2",
                ["displayName"] = "Bob",
            }
        );
        Assert.NotEqual(true, success.IsError);
        JsonElement structured = GetStructured(success);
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
    public async Task UpdateAccount_ExplicitAccountUsesAuthorizationCheckWithoutListing()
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
            scopes: [Scopes.UsersWrite],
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
    public async Task UpdateAccount_MapsConflictWithReadableCurrentVersion()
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
            scopes: [Scopes.UsersWrite],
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
    public async Task DeleteAccount_RequiresMatchingDisplayNameAndQueuesDeletion()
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
        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> queued =
            new EmptySuccessResult();
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(queued));

        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult missingDisplayName = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1" }
        );
        AssertError(missingDisplayName, McpToolException.ValidationErrorCode);

        CallToolResult mismatchedDisplayName = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Not Alice" }
        );
        AssertError(mismatchedDisplayName, McpToolException.ValidationErrorCode);
        Assert.Equal(
            "displayName",
            GetErrorDetails(mismatchedDisplayName).GetProperty("field").GetString()
        );
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();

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
    public async Task DeleteAccount_MapsNotFoundAndConflict()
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
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient client = await host.ConnectAsync(subject: "alice");

        CallToolResult conflictResult = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );
        AssertError(conflictResult, McpToolException.VersionConflictCode);
        Assert.Equal(
            "v2",
            GetErrorDetails(conflictResult).GetProperty("currentVersion").GetString()
        );

        DatabaseResultVariant<EmptySuccessResult, ConflictResult, UserNotFoundResult> missing =
            new UserNotFoundResult(1);
        A.CallTo(() =>
                usersService.QueueUserDeleteAsync(A<long>._, A<string>._, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(missing));

        CallToolResult missingResult = await InvokeAccountToolAsync(
            client,
            DeleteAccountTool.ToolName,
            new Dictionary<string, object?> { ["version"] = "v1", ["displayName"] = "Alice" }
        );
        AssertError(missingResult, McpToolException.NotFoundCode);
    }

    [Fact]
    public async Task AccountMutationTools_AreGatewayVisibleOnlyWithUsersWriteScope()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        await using McpTestHost hiddenHost = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead],
            usersService: usersService
        );
        await using McpTestClient hiddenClient = await hiddenHost.ConnectAsync();

        CallToolResult hiddenList = await CallGatewayAsync(hiddenClient, ListToolsTool.ToolName);
        string[] hiddenAccountNames =
        [
            .. GetStructured(hiddenList)
                .GetProperty("items")
                .EnumerateArray()
                .Where(item =>
                    item.GetProperty("category").GetString() == McpToolCategories.Accounts
                )
                .Select(item => item.GetProperty("name").GetString()!),
        ];
        Assert.Equal(["list_my_accounts"], hiddenAccountNames);

        CallToolResult hiddenCreate = await InvokeAccountToolAsync(
            hiddenClient,
            CreateAccountTool.ToolName,
            new Dictionary<string, object?> { ["displayName"] = "Alice" }
        );
        AssertError(hiddenCreate, McpToolException.UnknownToolCode);

        await using McpTestHost visibleHost = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersWrite],
            usersService: usersService
        );
        await using McpTestClient visibleClient = await visibleHost.ConnectAsync();

        CallToolResult visibleList = await CallGatewayAsync(visibleClient, ListToolsTool.ToolName);
        JsonElement[] visibleItems =
        [
            .. GetStructured(visibleList).GetProperty("items").EnumerateArray(),
        ];
        string[] visibleAccountNames =
        [
            .. visibleItems
                .Where(item =>
                    item.GetProperty("category").GetString() == McpToolCategories.Accounts
                )
                .Select(item => item.GetProperty("name").GetString()!),
        ];
        Assert.Equal(["create_account", "delete_account", "update_account"], visibleAccountNames);

        CallToolResult deleteDescriptor = await CallGatewayAsync(
            visibleClient,
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = DeleteAccountTool.ToolName }
        );
        Assert.NotEqual(true, deleteDescriptor.IsError);
        JsonElement descriptor = GetStructured(deleteDescriptor);
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.False(annotations.GetProperty("idempotentHint").GetBoolean());
        JsonElement inputSchema = descriptor.GetProperty("inputSchema");
        Assert.True(inputSchema.GetProperty("properties").TryGetProperty("account", out _));
        Assert.True(inputSchema.GetProperty("properties").TryGetProperty("displayName", out _));
    }

    private static Task<CallToolResult> InvokeAccountToolAsync(
        McpTestClient client,
        Dictionary<string, object?> arguments
    ) => InvokeAccountToolAsync(client, ListMyAccountsTool.ToolName, arguments);

    private static Task<CallToolResult> InvokeAccountToolAsync(
        McpTestClient client,
        string toolName,
        Dictionary<string, object?> arguments
    ) =>
        CallGatewayAsync(
            client,
            InvokeToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = toolName, ["arguments"] = arguments }
        );

    private static async Task<CallToolResult> CallGatewayAsync(
        McpTestClient client,
        string name,
        IReadOnlyDictionary<string, object?>? arguments = null
    )
    {
        CallToolRequestParams parameters = new()
        {
            Name = name,
            Arguments = ToArguments(arguments),
        };
        return await client.Client.CallToolAsync(parameters);
    }

    private static Dictionary<string, JsonElement> ToArguments(
        IReadOnlyDictionary<string, object?>? arguments
    )
    {
        if (arguments is null || arguments.Count == 0)
        {
            return new Dictionary<string, JsonElement>();
        }

        JsonElement serialized = JsonSerializer.SerializeToElement(arguments);
        return serialized.Deserialize<Dictionary<string, JsonElement>>()!;
    }

    private static JsonElement GetStructured(CallToolResult result)
    {
        Assert.NotNull(result.StructuredContent);
        return result.StructuredContent.Value;
    }

    private static void AssertError(CallToolResult result, string expectedCode)
    {
        Assert.True(result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement error = structured.GetProperty("error");
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        Assert.Equal(structured.GetRawText(), textBlock.Text);
    }

    private static JsonElement GetErrorDetails(CallToolResult result)
    {
        Assert.True(result.IsError);
        return GetStructured(result).GetProperty("error").GetProperty("details");
    }
}
