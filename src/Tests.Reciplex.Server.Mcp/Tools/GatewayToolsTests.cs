using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class GatewayToolsTests
{
    [Fact]
    public async Task GetToolAsync_ScopedTool_ReturnsExactSdkDescriptorWithoutExecuting()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();
        Assert.True(catalog.TryGetEntry("error_target", out var entry));

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "error_target" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        Assert.Equal(entry.ProtocolTool.Name, descriptor.GetProperty("name").GetString());
        Assert.Equal(entry.Metadata.Category, descriptor.GetProperty("category").GetString());
        Assert.Null(entry.ProtocolTool.Title);
        Assert.False(descriptor.TryGetProperty("title", out _));
        Assert.Equal(
            entry.ProtocolTool.Description,
            descriptor.GetProperty("description").GetString()
        );
        AssertJsonEqual(entry.ProtocolTool.InputSchema, descriptor.GetProperty("inputSchema"));
        AssertJsonEqual(
            entry.ProtocolTool.OutputSchema!.Value,
            descriptor.GetProperty("outputSchema")
        );
        Assert.Null(entry.ProtocolTool.Annotations);
        Assert.False(descriptor.TryGetProperty("annotations", out _));
    }

    [Theory]
    [InlineData("get_missing_name", "arguments", "Invalid arguments.")]
    [InlineData("get_null_name", "name", "Tool name is required.")]
    [InlineData("invoke_missing_name", "arguments", "Invalid arguments.")]
    [InlineData("invoke_null_name", "name", "Tool name is required.")]
    [InlineData("invoke_missing_arguments", "arguments", "Invalid arguments.")]
    [InlineData("invoke_null_arguments", "arguments", "Arguments must be an object.")]
    public async Task GatewayTool_MissingOrNullRequiredArgument_ReturnsValidationError(
        string scenario,
        string expectedField,
        string expectedMessage
    )
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        (string GatewayName, Dictionary<string, object?> Arguments) call = scenario switch
        {
            "get_missing_name" => (GatewayTools.ToolNames.GetTool, new()),
            "get_null_name" => (GatewayTools.ToolNames.GetTool, new() { ["name"] = null }),
            "invoke_missing_name" => (
                GatewayTools.ToolNames.InvokeTool,
                new() { ["arguments"] = new Dictionary<string, object?>() }
            ),
            "invoke_null_name" => (
                GatewayTools.ToolNames.InvokeTool,
                new() { ["name"] = null, ["arguments"] = new Dictionary<string, object?>() }
            ),
            "invoke_missing_arguments" => (
                GatewayTools.ToolNames.InvokeTool,
                new() { ["name"] = "validate_target" }
            ),
            "invoke_null_arguments" => (
                GatewayTools.ToolNames.InvokeTool,
                new() { ["name"] = "validate_target", ["arguments"] = null }
            ),
            _ => throw new InvalidOperationException(),
        };

        CallToolResult result = await CallGatewayAsync(client, call.GatewayName, call.Arguments);

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(expectedField, details.GetProperty("field").GetString());
        Assert.Equal(expectedMessage, details.GetProperty("message").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_WithMeta_ForwardsMetaToTargetTool()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await client.Client.CallToolAsync(
            new CallToolRequestParams
            {
                Name = GatewayTools.ToolNames.InvokeTool,
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["name"] = JsonSerializer.SerializeToElement("meta_target"),
                    ["arguments"] = JsonSerializer.SerializeToElement(
                        new Dictionary<string, object?>()
                    ),
                },
                Meta = new JsonObject { ["traceId"] = "trace-123" },
            }
        );

        Assert.NotEqual(true, result.IsError);
        using JsonDocument meta = JsonDocument.Parse(
            GetStructured(result).GetProperty("metaJson").GetString()!
        );
        Assert.Equal("trace-123", meta.RootElement.GetProperty("traceId").GetString());
    }

    [Theory]
    [InlineData("book_read_secret")]
    [InlineData("book_read_secre")]
    [InlineData(GatewayTools.ToolNames.ListTools)]
    public async Task GetToolAsync_HiddenMissingOrGatewayTool_ReturnsUnknownToolWithoutDetails(
        string toolName
    )
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = toolName }
        );

        AssertError(result, McpToolException.UnknownToolCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
    }

    [Theory]
    [InlineData("book_read_secret")]
    [InlineData("book_read_secre")]
    public async Task InvokeToolAsync_HiddenOrMissingScopedTool_ReturnsUnknownToolError(
        string toolName
    )
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = toolName,
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task GetToolAsync_DeleteAccountTool_ReturnsDestructiveDescriptor()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite]
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = AccountsTools.ToolNames.DeleteAccount }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        Assert.Equal("Delete account", descriptor.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(descriptor.GetProperty("description").GetString()));
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        JsonElement properties = descriptor.GetProperty("inputSchema").GetProperty("properties");
        Assert.True(properties.TryGetProperty("account", out _));
        Assert.True(properties.TryGetProperty("displayName", out _));
    }

    [Theory]
    [InlineData("read", "book_read", "read")]
    [InlineData("write", "book_write", "write")]
    [InlineData("both", "book_dual", "dual")]
    [InlineData("both", "book_split_dual", "split-dual")]
    public async Task InvokeToolAsync_PermittedScopedTool_InvokesTarget(
        string scopeScenario,
        string targetName,
        string expectedValue
    )
    {
        string[] scopes =
            scopeScenario == "read" ? [Scopes.BooksRead] : [Scopes.BooksRead, Scopes.BooksWrite];
        await using McpTestHost host = await StartScopeHostAsync(scopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = targetName,
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(expectedValue, GetStructured(result).GetProperty("value").GetString());
    }

    [Fact]
    public async Task GetToolAsync_SplitDualScopeAttributes_RequiresBothScopes()
    {
        await using McpTestHost readOnlyHost = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient readOnlyClient = await readOnlyHost.ConnectAsync();
        CallToolResult hidden = await CallGatewayAsync(
            readOnlyClient,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "book_split_dual" }
        );
        AssertError(hidden, McpToolException.UnknownToolCode);

        await using McpTestHost bothHost = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient bothClient = await bothHost.ConnectAsync();
        CallToolResult visible = await CallGatewayAsync(
            bothClient,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "book_split_dual" }
        );
        Assert.NotEqual(true, visible.IsError);
    }

    [Fact]
    public async Task InvokeToolAsync_ContextTarget_PreservesInjectedContext()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "context_target",
            new Dictionary<string, object?> { ["marker"] = "marker-value" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement context = GetStructured(result);
        Assert.Equal("context_target", context.GetProperty("toolName").GetString());
        Assert.Equal("test-subject", context.GetProperty("subject").GetString());
        Assert.Equal("marker-service", context.GetProperty("marker").GetString());
        Assert.Equal("tools/call", context.GetProperty("jsonRpcMethod").GetString());
        Assert.True(context.GetProperty("hasServer").GetBoolean());
        Assert.True(context.GetProperty("canBeCanceled").GetBoolean());
    }

    [Fact]
    public async Task InvokeToolAsync_PassthroughSuccessTarget_ReturnsResultUnchanged()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "passthrough_target",
            new Dictionary<string, object?> { ["mode"] = "ok", ["value"] = "v" }
        );

        Assert.False(result.IsError);
        Assert.Equal(
            ["custom:v", "second-block"],
            result.Content.Cast<TextContentBlock>().Select(block => block.Text)
        );
        Assert.Equal("v", GetStructured(result).GetProperty("echoed").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_PassthroughErrorTarget_ReturnsResultUnchanged()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "passthrough_target",
            new Dictionary<string, object?> { ["mode"] = "error", ["value"] = "v" }
        );

        Assert.True(result.IsError);
        Assert.Equal(
            "custom-error-text",
            Assert.Single(result.Content.Cast<TextContentBlock>()).Text
        );
        Assert.Equal("custom", GetStructured(result).GetProperty("reason").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_ValidArguments_BindsAndReturnsTargetResult()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?> { ["value"] = "ok", ["count"] = 2 }
        );

        Assert.Equal("ok", GetStructured(result).GetProperty("value").GetString());
        Assert.Equal(2, GetStructured(result).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task InvokeToolAsync_ValidDtoArgument_BindsAndReturnsTargetResult()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "dto_target",
            new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["value"] = "dto" },
            }
        );

        Assert.Equal("dto", GetStructured(result).GetProperty("value").GetString());
    }

    [Theory]
    [InlineData("missing_argument")]
    [InlineData("wrong_type")]
    [InlineData("unknown_dto_field")]
    [InlineData("unknown_gateway_argument")]
    public async Task InvokeToolAsync_InvalidArguments_ReturnsValidationError(string scenario)
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        CallToolResult result = scenario switch
        {
            "missing_argument" => await InvokeTargetAsync(
                client,
                "validate_target",
                new Dictionary<string, object?>()
            ),
            "wrong_type" => await InvokeTargetAsync(
                client,
                "validate_target",
                new Dictionary<string, object?> { ["value"] = "ok", ["count"] = "two" }
            ),
            "unknown_dto_field" => await InvokeTargetAsync(
                client,
                "dto_target",
                new Dictionary<string, object?>
                {
                    ["input"] = new Dictionary<string, object?>
                    {
                        ["value"] = "dto",
                        ["extra"] = true,
                    },
                }
            ),
            "unknown_gateway_argument" => await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.InvokeTool,
                new Dictionary<string, object?>
                {
                    ["name"] = "validate_target",
                    ["arguments"] = new Dictionary<string, object?> { ["value"] = "ok" },
                    ["extra"] = true,
                }
            ),
            _ => throw new InvalidOperationException(),
        };

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task InvokeToolAsync_ToolException_ReturnsMappedError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "error_target",
            new Dictionary<string, object?>()
        );

        AssertError(result, "not_found");
        JsonElement error = GetStructured(result).GetProperty("error");
        Assert.Equal("Target was not found.", error.GetProperty("message").GetString());
        Assert.Equal("book", error.GetProperty("details").GetProperty("resource").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_UnexpectedException_ReturnsSanitizedInternalError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "unexpected_target",
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.InternalErrorCode);
        Assert.Equal(
            "An unexpected error occurred.",
            GetStructured(result).GetProperty("error").GetProperty("message").GetString()
        );
        Assert.DoesNotContain("secret internal detail", GetStructured(result).GetRawText());
    }

    [Fact]
    public async Task ListToolsAsync_DefaultHost_ReturnsGatewayToolsWithAnnotations()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();

        Assert.Equal(
            [
                GatewayTools.ToolNames.GetTool,
                GatewayTools.ToolNames.InvokeTool,
                GatewayTools.ToolNames.ListTools,
                GatewayTools.ToolNames.SearchTools,
            ],
            tools.Select(tool => tool.Name).ToArray()
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == GatewayTools.ToolNames.ListTools),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == GatewayTools.ToolNames.GetTool),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == GatewayTools.ToolNames.InvokeTool),
            readOnly: false,
            destructive: true,
            idempotent: false,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == GatewayTools.ToolNames.SearchTools),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithPagingTools_ReturnsCompactSummariesInNameOrder()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement items = structured.GetProperty("items");
        Assert.Equal(
            [
                BooksTools.ToolNames.GetBook,
                RecipesTools.ToolNames.GetRecipe,
                BooksTools.ToolNames.ListBooks,
                RecipesTools.ToolNames.ListRecipes,
                "p_alpha",
                "p_beta",
                "p_delta",
                "p_epsilon",
                "p_gamma",
                DiscoveryTools.ToolNames.SearchLibrary,
            ],
            items.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray()
        );
        Assert.False(structured.TryGetProperty("nextCursor", out _));
        foreach (JsonElement item in items.EnumerateArray())
        {
            Assert.Equal(
                ["annotations", "category", "name", "summary"],
                item.EnumerateObject()
                    .Select(property => property.Name)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray()
            );
        }
    }

    [Fact]
    public async Task ListToolsAsync_WithLimitAndCursor_ReturnsPages()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult firstResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );
        JsonElement firstPage = GetStructured(firstResult);
        string cursor = firstPage.GetProperty("nextCursor").GetString()!;
        CallToolResult secondResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor }
        );

        Assert.Equal(
            [BooksTools.ToolNames.GetBook, RecipesTools.ToolNames.GetRecipe],
            ItemNames(firstPage)
        );
        Assert.Equal(RecipesTools.ToolNames.GetRecipe, cursor);
        Assert.Equal(
            [BooksTools.ToolNames.ListBooks, RecipesTools.ToolNames.ListRecipes],
            ItemNames(GetStructured(secondResult))
        );
    }

    [Theory]
    [InlineData("changed_limit")]
    [InlineData("changed_category")]
    [InlineData("missing_cursor_boundary")]
    public async Task ListToolsAsync_ChangedParameters_UsesRequestParameters(string scenario)
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        (Dictionary<string, object?> Arguments, string[] Expected) call = scenario switch
        {
            "changed_limit" => (
                new() { ["limit"] = 3, ["cursor"] = "p_beta" },
                ["p_delta", "p_epsilon", "p_gamma"]
            ),
            "changed_category" => (
                new() { ["category"] = McpToolCategories.Recipes, ["cursor"] = "p_beta" },
                ["p_delta", "p_gamma"]
            ),
            "missing_cursor_boundary" => (
                new() { ["limit"] = 2, ["cursor"] = "p_beta_removed" },
                ["p_delta", "p_epsilon"]
            ),
            _ => throw new InvalidOperationException(),
        };

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            call.Arguments
        );

        Assert.Equal(call.Expected, ItemNames(GetStructured(result)));
    }

    [Theory]
    [InlineData("cursor", " ")]
    [InlineData("limit", 0)]
    [InlineData("limit", 51)]
    [InlineData("limit", "many")]
    [InlineData("category", "not-a-category")]
    public async Task ListToolsAsync_InvalidArgument_ReturnsValidationError(
        string argumentName,
        object argumentValue
    )
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { [argumentName] = argumentValue }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task ListToolsAsync_WithReadScope_ListsReadableScopedTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        Assert.Equal(
            [
                "book_read",
                BooksTools.ToolNames.GetBook,
                RecipesTools.ToolNames.GetRecipe,
                BooksTools.ToolNames.ListBooks,
                RecipesTools.ToolNames.ListRecipes,
                DiscoveryTools.ToolNames.SearchLibrary,
            ],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithScopedTools_DoesNotListGatewayTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        string[] gatewayNames =
        [
            GatewayTools.ToolNames.GetTool,
            GatewayTools.ToolNames.InvokeTool,
            GatewayTools.ToolNames.ListTools,
            GatewayTools.ToolNames.SearchTools,
        ];
        Assert.DoesNotContain(ItemNames(GetStructured(result)), gatewayNames.Contains);
    }

    [Theory]
    [InlineData("users_read", "list_my_accounts")]
    [InlineData(
        "users_read_write",
        "create_account,delete_account,list_my_accounts,update_account"
    )]
    [InlineData("users_write", "")]
    public async Task ListToolsAsync_AccountScopes_FilterAccountTools(
        string scopeScenario,
        string expectedNames
    )
    {
        string[] scopes = scopeScenario switch
        {
            "users_read" => [Scopes.UsersRead],
            "users_read_write" => [Scopes.UsersRead, Scopes.UsersWrite],
            _ => [Scopes.UsersWrite],
        };
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: scopes);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal(expectedNames, string.Join(',', accountNames));
    }

    private static void AssertGatewayAnnotations(
        McpClientTool tool,
        bool readOnly,
        bool destructive,
        bool idempotent,
        bool openWorld
    )
    {
        ToolAnnotations annotations = Assert.IsType<ToolAnnotations>(tool.ProtocolTool.Annotations);
        Assert.Equal(readOnly, annotations.ReadOnlyHint);
        Assert.Equal(destructive, annotations.DestructiveHint);
        Assert.Equal(idempotent, annotations.IdempotentHint);
        Assert.Equal(openWorld, annotations.OpenWorldHint);
    }
}
