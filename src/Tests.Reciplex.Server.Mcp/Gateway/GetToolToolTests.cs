using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Accounts;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Discovery;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using static Tests.Reciplex.Server.Mcp.Gateway.McpGatewayTestHelper;

namespace Tests.Reciplex.Server.Mcp.Gateway;

public sealed class GetToolToolTests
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = "error_target" }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        Assert.Equal(entry.ProtocolTool.Name, descriptor.GetProperty("name").GetString());
        Assert.Equal(entry.Metadata.Category, descriptor.GetProperty("category").GetString());
        Assert.Equal(entry.ProtocolTool.Title, descriptor.GetProperty("title").GetString());
        Assert.Equal(
            entry.ProtocolTool.Description,
            descriptor.GetProperty("description").GetString()
        );
        AssertJsonEqual(entry.ProtocolTool.InputSchema, descriptor.GetProperty("inputSchema"));
        Assert.True(descriptor.TryGetProperty("outputSchema", out JsonElement outputSchema));
        AssertJsonEqual(entry.ProtocolTool.OutputSchema!.Value, outputSchema);
        AssertJsonEqual(
            JsonSerializer.SerializeToElement(entry.ProtocolTool.Annotations),
            descriptor.GetProperty("annotations")
        );
    }

    [Fact]
    public async Task GetToolAsync_HiddenScopedTool_ReturnsUnknownToolErrorWithoutDetails()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            GetToolTool.ToolName,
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = "book_read_secret" }
        );
        CallToolResult missingResult = await CallGatewayAsync(
            client,
            GetToolTool.ToolName,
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = ListToolsTool.ToolName }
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = ListMyAccountsTool.ToolName }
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = ListMyAccountsTool.ToolName }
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = DeleteAccountTool.ToolName }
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
            GetToolTool.ToolName,
            new Dictionary<string, object?> { ["name"] = SearchLibraryTool.ToolName }
        );

        Assert.NotEqual(true, result.IsError);
        JsonElement descriptor = GetStructured(result);
        Assert.Equal(SearchLibraryTool.ToolName, descriptor.GetProperty("name").GetString());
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
}
