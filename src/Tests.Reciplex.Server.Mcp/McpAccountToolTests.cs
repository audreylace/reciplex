using System.Text.Json;
using FakeItEasy;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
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

    private static Task<CallToolResult> InvokeAccountToolAsync(
        McpTestClient client,
        Dictionary<string, object?> arguments
    ) =>
        CallGatewayAsync(
            client,
            InvokeToolTool.ToolName,
            new Dictionary<string, object?>
            {
                ["name"] = AccountTools.ListMyAccountsToolName,
                ["arguments"] = arguments,
            }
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
}
