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
        Assert.True(descriptor.TryGetProperty("outputSchema", out JsonElement outputSchema));
        AssertJsonEqual(entry.ProtocolTool.OutputSchema!.Value, outputSchema);
        Assert.Null(entry.ProtocolTool.Annotations);
        Assert.False(descriptor.TryGetProperty("annotations", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetToolAsync_MissingOrNullName_ReturnsValidationError(bool explicitNull)
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        Dictionary<string, object?> arguments = explicitNull
            ? new Dictionary<string, object?> { ["name"] = null }
            : new Dictionary<string, object?>();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(explicitNull ? "name" : "arguments", details.GetProperty("field").GetString());
        Assert.Equal(
            explicitNull ? "Tool name is required." : "Invalid arguments.",
            details.GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeToolAsync_MissingOrNullName_ReturnsValidationError(bool explicitNull)
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        Dictionary<string, object?> arguments = new()
        {
            ["arguments"] = new Dictionary<string, object?>(),
        };
        if (explicitNull)
        {
            arguments["name"] = null;
        }

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal(explicitNull ? "name" : "arguments", details.GetProperty("field").GetString());
        Assert.Equal(
            explicitNull ? "Tool name is required." : "Invalid arguments.",
            details.GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeToolAsync_MissingOrNullArguments_ReturnsValidationError(
        bool explicitNull
    )
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();
        Dictionary<string, object?> arguments = new() { ["name"] = "validate_target" };
        if (explicitNull)
        {
            arguments["arguments"] = null;
        }

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            arguments
        );

        AssertError(result, McpToolException.ValidationErrorCode);
        JsonElement details = GetErrorDetails(result);
        Assert.Equal("arguments", details.GetProperty("field").GetString());
        Assert.Equal(
            explicitNull ? "Arguments must be an object." : "Invalid arguments.",
            details.GetProperty("message").GetString()
        );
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
        JsonElement structured = GetStructured(result);
        using JsonDocument meta = JsonDocument.Parse(
            structured.GetProperty("metaJson").GetString()!
        );
        Assert.Equal("trace-123", meta.RootElement.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task GetToolAsync_HiddenScopedTool_ReturnsUnknownToolErrorWithoutDetails()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "book_read_secret" }
        );

        AssertError(result, McpToolException.UnknownToolCode);
        Assert.False(GetStructured(result).GetProperty("error").TryGetProperty("details", out _));
    }

    [Fact]
    public async Task GetToolAsync_MissingScopedTool_ReturnsSameErrorShapeAsHidden()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult hiddenResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "book_read_secret" }
        );
        CallToolResult missingResult = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = "book_read_secre" }
        );

        AssertError(missingResult, McpToolException.UnknownToolCode);
        Assert.Equal(ErrorEnvelopeShape(hiddenResult), ErrorEnvelopeShape(missingResult));
    }

    [Fact]
    public async Task GetToolAsync_GatewayToolName_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = GatewayTools.ToolNames.ListTools }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task GetToolAsync_ListMyAccountsTool_ReturnsDescriptor()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.UsersRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = AccountsTools.ToolNames.ListMyAccounts }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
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
        Assert.Empty(
            descriptor.GetProperty("inputSchema").GetProperty("properties").EnumerateObject()
        );
        JsonElement outputSchema = descriptor.GetProperty("outputSchema");
        Assert.Equal("array", outputSchema.GetProperty("type").GetString());
        Assert.Equal(
            ["accountKey", "displayName", "version"],
            outputSchema
                .GetProperty("items")
                .GetProperty("required")
                .EnumerateArray()
                .Select(item => item.GetString())
        );
    }

    [Fact]
    public async Task GetToolAsync_ListMyAccountsToolWithoutUsersReadScope_ReturnsUnknownTool()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = AccountsTools.ToolNames.ListMyAccounts }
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
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.False(annotations.GetProperty("idempotentHint").GetBoolean());
        JsonElement properties = descriptor.GetProperty("inputSchema").GetProperty("properties");
        Assert.True(properties.TryGetProperty("account", out _));
        Assert.True(properties.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task GetToolAsync_SearchLibraryTool_ReturnsReadOnlyDescriptorWithUnifiedOutput()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.GetTool,
            new Dictionary<string, object?> { ["name"] = DiscoveryTools.ToolNames.SearchLibrary }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        Assert.Equal(
            DiscoveryTools.ToolNames.SearchLibrary,
            descriptor.GetProperty("name").GetString()
        );
        Assert.Equal(McpToolCategories.Discovery, descriptor.GetProperty("category").GetString());
        JsonElement annotations = descriptor.GetProperty("annotations");
        Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());
        Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());
        JsonElement inputProperties = descriptor
            .GetProperty("inputSchema")
            .GetProperty("properties");
        Assert.True(inputProperties.TryGetProperty("query", out _));
        Assert.True(inputProperties.TryGetProperty("bookKeys", out _));
        Assert.True(inputProperties.TryGetProperty("kinds", out _));
        Assert.True(inputProperties.TryGetProperty("limit", out _));
        Assert.True(inputProperties.TryGetProperty("offset", out _));
        Assert.True(inputProperties.TryGetProperty("account", out _));
        JsonElement outputProperties = descriptor
            .GetProperty("outputSchema")
            .GetProperty("properties");
        Assert.True(outputProperties.TryGetProperty("nextOffset", out _));
        Assert.False(outputProperties.TryGetProperty("nextCursor", out _));
        JsonElement outputItems = outputProperties.GetProperty("items").GetProperty("items");
        string[] variants =
        [
            .. outputItems
                .GetProperty("anyOf")
                .EnumerateArray()
                .Select(item =>
                    item.GetProperty("properties")
                        .GetProperty("kind")
                        .GetProperty("const")
                        .GetString()!
                ),
        ];
        Assert.Equal(["recipe", "book"], variants);
    }

    [Fact]
    public async Task InvokeToolAsync_WithReadScope_InvokesReadableScopedTool()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("read", GetStructured(result).GetProperty("value").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_HiddenScopedTool_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read_secret",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task InvokeToolAsync_MissingScopedTool_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read_secre",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        AssertError(result, McpToolException.UnknownToolCode);
    }

    [Fact]
    public async Task InvokeToolAsync_WithWriteScope_InvokesWriteScopedTool()
    {
        await using McpTestHost host = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_write",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("write", GetStructured(result).GetProperty("value").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_WithDualScope_InvokesDualScopedTool()
    {
        await using McpTestHost host = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_dual",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("dual", GetStructured(result).GetProperty("value").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_WithSplitDualScopeAttributes_InvokesDualScopedTool()
    {
        await using McpTestHost host = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "book_split_dual",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("split-dual", GetStructured(result).GetProperty("value").GetString());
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
        TextContentBlock[] blocks = result.Content.Cast<TextContentBlock>().ToArray();
        Assert.Equal(["custom:v", "second-block"], blocks.Select(block => block.Text));
        JsonElement structured = GetStructured(result);
        Assert.Equal("v", structured.GetProperty("echoed").GetString());
        Assert.False(structured.TryGetProperty("error", out _));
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
        TextContentBlock block = Assert.Single(result.Content.Cast<TextContentBlock>());
        Assert.Equal("custom-error-text", block.Text);
        JsonElement structured = GetStructured(result);
        Assert.Equal("custom", structured.GetProperty("reason").GetString());
        Assert.False(structured.TryGetProperty("error", out _));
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

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        Assert.Equal("ok", structured.GetProperty("value").GetString());
        Assert.Equal(2, structured.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task InvokeToolAsync_MissingRequiredArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task InvokeToolAsync_WrongArgumentType_ReturnsValidationError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?> { ["value"] = "ok", ["count"] = "two" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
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

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("dto", GetStructured(result).GetProperty("value").GetString());
    }

    [Fact]
    public async Task InvokeToolAsync_UnknownDtoField_ReturnsValidationError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            "dto_target",
            new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["value"] = "dto", ["extra"] = true },
            }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task InvokeToolAsync_UnknownGatewayArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = "validate_target",
                ["arguments"] = new Dictionary<string, object?> { ["value"] = "ok" },
                ["extra"] = true,
            }
        );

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
        JsonElement error = GetStructured(result).GetProperty("error");
        Assert.Equal("An unexpected error occurred.", error.GetProperty("message").GetString());
        Assert.DoesNotContain("secret internal detail", GetStructured(result).GetRawText());
        Assert.DoesNotContain(
            "secret internal detail",
            ((TextContentBlock)Assert.Single(result.Content)).Text
        );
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
            string[] propertyNames = item.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(["annotations", "category", "name", "summary"], propertyNames);
            Assert.False(item.TryGetProperty("description", out _));
            Assert.False(item.TryGetProperty("inputSchema", out _));
            Assert.False(item.TryGetProperty("outputSchema", out _));
        }
    }

    [Fact]
    public async Task ListToolsAsync_WithCategoryFilter_ReturnsMatchingTools()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Recipes }
        );

        Assert.Equal(
            [
                RecipesTools.ToolNames.GetRecipe,
                RecipesTools.ToolNames.ListRecipes,
                "p_delta",
                "p_gamma",
            ],
            ItemNames(GetStructured(result))
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithEmptyCategory_ReturnsEmptyPage()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Accounts }
        );

        JsonElement structured = GetStructured(result);
        Assert.Empty(structured.GetProperty("items").EnumerateArray());
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task ListToolsAsync_WithInvalidCategory_ReturnsValidationError()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["category"] = "not-a-category" }
        );

        AssertError(result, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task ListToolsAsync_WithLimit_ReturnsFirstPageAndCursor()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(
            [BooksTools.ToolNames.GetBook, RecipesTools.ToolNames.GetRecipe],
            ItemNames(structured)
        );
        Assert.Equal(
            RecipesTools.ToolNames.GetRecipe,
            structured.GetProperty("nextCursor").GetString()
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithCursor_ReturnsNextPage()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_beta" }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(structured));
        Assert.Equal("p_epsilon", structured.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task ListToolsAsync_WithSecondPageCursor_ReturnsLastPageWithoutCursor()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_epsilon" }
        );

        JsonElement structured = GetStructured(result);
        Assert.Equal(["p_gamma", DiscoveryTools.ToolNames.SearchLibrary], ItemNames(structured));
        Assert.False(structured.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task ListToolsAsync_WithChangedLimitAndCursor_UsesRequestLimit()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 3, ["cursor"] = "p_beta" }
        );

        Assert.Equal(["p_delta", "p_epsilon", "p_gamma"], ItemNames(GetStructured(result)));
    }

    [Fact]
    public async Task ListToolsAsync_WithChangedCategoryAndCursor_FiltersFromBoundary()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?>
            {
                ["category"] = McpToolCategories.Recipes,
                ["cursor"] = "p_beta",
            }
        );

        Assert.Equal(["p_delta", "p_gamma"], ItemNames(GetStructured(result)));
    }

    [Fact]
    public async Task ListToolsAsync_WithMissingCursorBoundary_ReturnsToolsAfterBoundary()
    {
        await using McpTestHost host = await StartPagingHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.ListTools,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_beta_removed" }
        );

        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(GetStructured(result)));
    }

    [Theory]
    [InlineData("cursor", " ")]
    [InlineData("limit", 0)]
    [InlineData("limit", 51)]
    [InlineData("limit", "many")]
    public async Task ListToolsAsync_InvalidPagingArgument_ReturnsValidationError(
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
    public async Task ListToolsAsync_WithReadAndWriteScopes_ListsReadableScopedTools()
    {
        await using McpTestHost host = await StartScopeHostAsync([
            Scopes.BooksRead,
            Scopes.BooksWrite,
        ]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        Assert.Equal(
            [
                "book_dual",
                "book_read",
                "book_read_secret",
                "book_split_dual",
                "book_write",
                "create_book",
                "create_recipe",
                "delete_book",
                "delete_recipe",
                "disable_book_share_link",
                BooksTools.ToolNames.GetBook,
                RecipesTools.ToolNames.GetRecipe,
                BooksTools.ToolNames.ListBooks,
                RecipesTools.ToolNames.ListRecipes,
                "rotate_book_share_link",
                DiscoveryTools.ToolNames.SearchLibrary,
                BooksTools.ToolNames.UpdateBook,
                "update_recipe",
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
        ];
        Assert.DoesNotContain(ItemNames(GetStructured(result)), gatewayNames.Contains);
    }

    [Fact]
    public async Task ListToolsAsync_WithBooksReadScope_DoesNotListAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        Assert.DoesNotContain(
            AccountsTools.ToolNames.ListMyAccounts,
            GetStructured(result)
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString())
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersReadScope_ListsOnlyReadAccountTool()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.UsersRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal([AccountsTools.ToolNames.ListMyAccounts], accountNames);
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersReadAndWriteScopes_ListsAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.UsersRead, Scopes.UsersWrite]
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal(
            [
                AccountsTools.ToolNames.CreateAccount,
                AccountsTools.ToolNames.DeleteAccount,
                AccountsTools.ToolNames.ListMyAccounts,
                AccountsTools.ToolNames.UpdateAccount,
            ],
            accountNames
        );
    }

    [Fact]
    public async Task ListToolsAsync_WithUsersWriteScopeOnly_ListsNoAccountTools()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.UsersWrite]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, GatewayTools.ToolNames.ListTools);

        string[] accountNames = GetStructured(result)
            .GetProperty("items")
            .EnumerateArray()
            .Where(item => item.GetProperty("category").GetString() == McpToolCategories.Accounts)
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Empty(accountNames);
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
