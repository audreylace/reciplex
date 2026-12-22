using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpGatewayTests
{
    [Fact]
    public async Task GatewayToolsList_IsExactlyTheThreeGatewayToolsWithAnnotations()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();

        Assert.Equal(
            [
                McpGatewayTools.GetToolName,
                McpGatewayTools.InvokeToolName,
                McpGatewayTools.ListToolsName,
            ],
            tools.Select(tool => tool.Name).ToArray()
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == McpGatewayTools.ListToolsName),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == McpGatewayTools.GetToolName),
            readOnly: true,
            destructive: false,
            idempotent: true,
            openWorld: false
        );
        AssertGatewayAnnotations(
            tools.Single(tool => tool.Name == McpGatewayTools.InvokeToolName),
            readOnly: false,
            destructive: true,
            idempotent: false,
            openWorld: false
        );
    }

    [Fact]
    public async Task ListTools_ReturnsCompactSummariesWithoutSchemasInNameOrder()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<PagingTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(client, McpGatewayTools.ListToolsName);

        Assert.NotEqual(true, result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement items = structured.GetProperty("items");
        Assert.Equal(
            ["p_alpha", "p_beta", "p_delta", "p_epsilon", "p_gamma"],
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
    public async Task ListTools_FiltersByCategoryAndPaginatesFromLastToolName()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<PagingTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult recipesResult = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Recipes }
        );
        Assert.Equal(["p_delta", "p_gamma"], ItemNames(GetStructured(recipesResult)));

        CallToolResult emptyCategoryResult = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["category"] = McpToolCategories.Accounts }
        );
        JsonElement emptyCategory = GetStructured(emptyCategoryResult);
        Assert.Empty(emptyCategory.GetProperty("items").EnumerateArray());
        Assert.False(emptyCategory.TryGetProperty("nextCursor", out _));

        CallToolResult invalidCategory = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["category"] = "not-a-category" }
        );
        AssertError(invalidCategory, McpToolException.ValidationErrorCode);

        CallToolResult pageOne = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 2 }
        );
        JsonElement pageOneStructured = GetStructured(pageOne);
        Assert.Equal(["p_alpha", "p_beta"], ItemNames(pageOneStructured));
        string cursor1 = pageOneStructured.GetProperty("nextCursor").GetString()!;
        Assert.Equal("p_beta", cursor1);

        CallToolResult pageTwo = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor1 }
        );
        JsonElement pageTwoStructured = GetStructured(pageTwo);
        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(pageTwoStructured));
        string cursor2 = pageTwoStructured.GetProperty("nextCursor").GetString()!;
        Assert.Equal("p_epsilon", cursor2);

        CallToolResult pageThree = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = cursor2 }
        );
        JsonElement pageThreeStructured = GetStructured(pageThree);
        Assert.Equal(["p_gamma"], ItemNames(pageThreeStructured));
        Assert.False(pageThreeStructured.TryGetProperty("nextCursor", out _));

        CallToolResult changedLimit = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 3, ["cursor"] = cursor1 }
        );
        Assert.Equal(["p_delta", "p_epsilon", "p_gamma"], ItemNames(GetStructured(changedLimit)));

        CallToolResult changedCategory = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?>
            {
                ["category"] = McpToolCategories.Recipes,
                ["cursor"] = cursor1,
            }
        );
        Assert.Equal(["p_delta", "p_gamma"], ItemNames(GetStructured(changedCategory)));

        CallToolResult missingBoundary = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 2, ["cursor"] = "p_beta_removed" }
        );
        Assert.Equal(["p_delta", "p_epsilon"], ItemNames(GetStructured(missingBoundary)));

        CallToolResult emptyCursor = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["cursor"] = " " }
        );
        AssertError(emptyCursor, McpToolException.ValidationErrorCode);

        CallToolResult zeroLimit = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 0 }
        );
        AssertError(zeroLimit, McpToolException.ValidationErrorCode);

        CallToolResult overLimit = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = 51 }
        );
        AssertError(overLimit, McpToolException.ValidationErrorCode);

        CallToolResult badLimitType = await CallGatewayAsync(
            client,
            McpGatewayTools.ListToolsName,
            new Dictionary<string, object?> { ["limit"] = "many" }
        );
        AssertError(badLimitType, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task ScopedTools_AreHiddenFromGatewayAndCallableWithScope()
    {
        await using McpTestHost readHost = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );
        await using McpTestClient readClient = await readHost.ConnectAsync();

        CallToolResult readList = await CallGatewayAsync(readClient, McpGatewayTools.ListToolsName);
        Assert.Equal(["book_read"], ItemNames(GetStructured(readList)));

        CallToolResult readSuccess = await CallGatewayAsync(
            readClient,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        Assert.NotEqual(true, readSuccess.IsError);
        Assert.Equal("read", GetStructured(readSuccess).GetProperty("value").GetString());

        CallToolResult hiddenGet = await CallGatewayAsync(
            readClient,
            McpGatewayTools.GetToolName,
            new Dictionary<string, object?> { ["name"] = "book_read_secret" }
        );
        AssertError(hiddenGet, McpToolException.UnknownToolCode);
        Assert.False(
            GetStructured(hiddenGet).GetProperty("error").TryGetProperty("details", out _)
        );

        CallToolResult hiddenInvoke = await CallGatewayAsync(
            readClient,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read_secret",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        AssertError(hiddenInvoke, McpToolException.UnknownToolCode);

        CallToolResult missingGet = await CallGatewayAsync(
            readClient,
            McpGatewayTools.GetToolName,
            new Dictionary<string, object?> { ["name"] = "book_read_secre" }
        );
        AssertError(missingGet, McpToolException.UnknownToolCode);
        Assert.Equal(ErrorEnvelopeShape(hiddenGet), ErrorEnvelopeShape(missingGet));

        CallToolResult missingInvoke = await CallGatewayAsync(
            readClient,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "book_read_secre",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        AssertError(missingInvoke, McpToolException.UnknownToolCode);

        await using McpTestHost writeHost = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead, Scopes.BooksWrite],
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );
        await using McpTestClient writeClient = await writeHost.ConnectAsync();

        CallToolResult writeList = await CallGatewayAsync(
            writeClient,
            McpGatewayTools.ListToolsName
        );
        Assert.Equal(
            ["book_dual", "book_read", "book_read_secret", "book_write"],
            ItemNames(GetStructured(writeList))
        );

        CallToolResult writeSuccess = await CallGatewayAsync(
            writeClient,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "book_write",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        Assert.NotEqual(true, writeSuccess.IsError);
        Assert.Equal("write", GetStructured(writeSuccess).GetProperty("value").GetString());

        CallToolResult dualSuccess = await CallGatewayAsync(
            writeClient,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "book_dual",
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        Assert.NotEqual(true, dualSuccess.IsError);
        Assert.Equal("dual", GetStructured(dualSuccess).GetProperty("value").GetString());
    }

    [Fact]
    public async Task GetTool_ReturnsExactSdkDescriptorWithoutExecuting()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();
        Assert.True(catalog.TryGetEntry("error_target", out var entry));

        CallToolResult result = await CallGatewayAsync(
            client,
            McpGatewayTools.GetToolName,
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
    public async Task GatewayNames_AreNotCatalogEntries()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();

        string[] gatewayNames = [.. catalog.GatewayTools.Select(tool => tool.ProtocolTool.Name)];
        Assert.Equal(
            [
                McpGatewayTools.GetToolName,
                McpGatewayTools.InvokeToolName,
                McpGatewayTools.ListToolsName,
            ],
            gatewayNames
        );
        foreach (string gatewayName in gatewayNames)
        {
            Assert.False(catalog.TryGetEntry(gatewayName, out _));
        }

        CallToolResult getResult = await CallGatewayAsync(
            client,
            McpGatewayTools.GetToolName,
            new Dictionary<string, object?> { ["name"] = McpGatewayTools.ListToolsName }
        );
        AssertError(getResult, McpToolException.UnknownToolCode);

        CallToolResult invokeResult = await CallGatewayAsync(
            client,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = McpGatewayTools.ListToolsName,
                ["arguments"] = new Dictionary<string, object?>(),
            }
        );
        AssertError(invokeResult, McpToolException.UnknownToolCode);

        CallToolResult listResult = await CallGatewayAsync(client, McpGatewayTools.ListToolsName);
        Assert.DoesNotContain(ItemNames(GetStructured(listResult)), gatewayNames.Contains);
    }

    [Fact]
    public async Task InvokeTool_PreservesContextAndReturnsTargetResultUnchanged()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult contextResult = await InvokeTargetAsync(
            client,
            "context_target",
            new Dictionary<string, object?> { ["marker"] = "marker-value" }
        );
        Assert.NotEqual(true, contextResult.IsError);
        JsonElement context = GetStructured(contextResult);
        Assert.Equal("context_target", context.GetProperty("toolName").GetString());
        Assert.Equal("test-subject", context.GetProperty("subject").GetString());
        Assert.Equal("marker-service", context.GetProperty("marker").GetString());
        Assert.Equal("tools/call", context.GetProperty("jsonRpcMethod").GetString());
        Assert.True(context.GetProperty("hasServer").GetBoolean());
        Assert.True(context.GetProperty("canBeCanceled").GetBoolean());

        CallToolResult passthroughSuccess = await InvokeTargetAsync(
            client,
            "passthrough_target",
            new Dictionary<string, object?> { ["mode"] = "ok", ["value"] = "v" }
        );
        Assert.False(passthroughSuccess.IsError);
        TextContentBlock[] successBlocks = passthroughSuccess
            .Content.Cast<TextContentBlock>()
            .ToArray();
        Assert.Equal(["custom:v", "second-block"], successBlocks.Select(block => block.Text));
        JsonElement successStructured = GetStructured(passthroughSuccess);
        Assert.Equal("v", successStructured.GetProperty("echoed").GetString());
        Assert.False(successStructured.TryGetProperty("error", out _));

        CallToolResult passthroughError = await InvokeTargetAsync(
            client,
            "passthrough_target",
            new Dictionary<string, object?> { ["mode"] = "error", ["value"] = "v" }
        );
        Assert.True(passthroughError.IsError);
        TextContentBlock errorBlock = Assert.Single(
            passthroughError.Content.Cast<TextContentBlock>()
        );
        Assert.Equal("custom-error-text", errorBlock.Text);
        JsonElement errorStructured = GetStructured(passthroughError);
        Assert.Equal("custom", errorStructured.GetProperty("reason").GetString());
        Assert.False(errorStructured.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task InvokeTool_UsesSdkTargetBindingAndValidation()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult success = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?> { ["value"] = "ok", ["count"] = 2 }
        );
        Assert.NotEqual(true, success.IsError);
        JsonElement successStructured = GetStructured(success);
        Assert.Equal("ok", successStructured.GetProperty("value").GetString());
        Assert.Equal(2, successStructured.GetProperty("count").GetInt32());

        CallToolResult missingRequired = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?>()
        );
        AssertError(missingRequired, McpToolException.ValidationErrorCode);

        CallToolResult wrongType = await InvokeTargetAsync(
            client,
            "validate_target",
            new Dictionary<string, object?> { ["value"] = "ok", ["count"] = "two" }
        );
        AssertError(wrongType, McpToolException.ValidationErrorCode);

        CallToolResult dtoSuccess = await InvokeTargetAsync(
            client,
            "dto_target",
            new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["value"] = "dto" },
            }
        );
        Assert.NotEqual(true, dtoSuccess.IsError);
        Assert.Equal("dto", GetStructured(dtoSuccess).GetProperty("value").GetString());

        CallToolResult dtoUnknownField = await InvokeTargetAsync(
            client,
            "dto_target",
            new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["value"] = "dto", ["extra"] = true },
            }
        );
        AssertError(dtoUnknownField, McpToolException.ValidationErrorCode);

        CallToolResult outerUnknownArgument = await CallGatewayAsync(
            client,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = "validate_target",
                ["arguments"] = new Dictionary<string, object?> { ["value"] = "ok" },
                ["extra"] = true,
            }
        );
        AssertError(outerUnknownArgument, McpToolException.ValidationErrorCode);
    }

    [Fact]
    public async Task InvokeTool_MapsTargetErrorsAndUnexpectedExceptions()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult targetError = await InvokeTargetAsync(
            client,
            "error_target",
            new Dictionary<string, object?>()
        );
        AssertError(targetError, "not_found");
        JsonElement error = GetStructured(targetError).GetProperty("error");
        Assert.Equal("Target was not found.", error.GetProperty("message").GetString());
        Assert.Equal("book", error.GetProperty("details").GetProperty("resource").GetString());

        CallToolResult unexpected = await InvokeTargetAsync(
            client,
            "unexpected_target",
            new Dictionary<string, object?>()
        );
        AssertError(unexpected, McpToolException.InternalErrorCode);
        JsonElement unexpectedError = GetStructured(unexpected).GetProperty("error");
        Assert.Equal(
            "An unexpected error occurred.",
            unexpectedError.GetProperty("message").GetString()
        );
        Assert.DoesNotContain("secret internal detail", GetStructured(unexpected).GetRawText());
        Assert.DoesNotContain(
            "secret internal detail",
            ((TextContentBlock)Assert.Single(unexpected.Content)).Text
        );
    }

    [Fact]
    public async Task InvokeTool_PropagatesCancellation()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await InvokeTargetAsync(
                client,
                "cancel_target",
                new Dictionary<string, object?>(),
                cancellation.Token
            )
        );
    }

    [Theory]
    [InlineData(typeof(MissingMetadataTools), "metadata")]
    [InlineData(typeof(MissingScopeTools), "RequireMcpScope")]
    [InlineData(typeof(DuplicateToolNamesTools), "Duplicate")]
    [InlineData(typeof(GatewayCollisionTools), "collides")]
    [InlineData(typeof(UnknownCategoryTools), "category")]
    public async Task StartupValidation_RejectsInvalidRegisteredTools(
        Type toolType,
        string expectedMessageFragment
    )
    {
        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            StartHostWithToolTypeAsync(toolType)
        );

        Assert.Contains(
            expectedMessageFragment,
            exception.ToString(),
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static Task<McpTestHost> StartHostWithToolTypeAsync(Type toolType)
    {
        return McpTestHost.StartAsync(configureMcp: mcp =>
        {
            if (toolType == typeof(MissingMetadataTools))
            {
                mcp.WithTools<MissingMetadataTools>();
            }
            else if (toolType == typeof(MissingScopeTools))
            {
                mcp.WithTools<MissingScopeTools>();
            }
            else if (toolType == typeof(DuplicateToolNamesTools))
            {
                mcp.WithTools<DuplicateToolNamesTools>();
            }
            else if (toolType == typeof(GatewayCollisionTools))
            {
                mcp.WithTools<GatewayCollisionTools>();
            }
            else if (toolType == typeof(UnknownCategoryTools))
            {
                mcp.WithTools<UnknownCategoryTools>();
            }
            else
            {
                throw new InvalidOperationException($"Unexpected tool type '{toolType}'.");
            }
        });
    }

    private static async Task<CallToolResult> CallGatewayAsync(
        McpTestClient client,
        string name,
        IReadOnlyDictionary<string, object?>? arguments = null,
        CancellationToken cancellationToken = default
    )
    {
        CallToolRequestParams parameters = new()
        {
            Name = name,
            Arguments = ToArguments(arguments),
        };
        return await client.Client.CallToolAsync(parameters, cancellationToken);
    }

    private static Task<CallToolResult> InvokeTargetAsync(
        McpTestClient client,
        string targetName,
        Dictionary<string, object?> targetArguments,
        CancellationToken cancellationToken = default
    ) =>
        CallGatewayAsync(
            client,
            McpGatewayTools.InvokeToolName,
            new Dictionary<string, object?>
            {
                ["name"] = targetName,
                ["arguments"] = targetArguments,
            },
            cancellationToken
        );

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

    private static string[] ErrorEnvelopeShape(CallToolResult result)
    {
        JsonElement error = GetStructured(result).GetProperty("error");
        return error
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] ItemNames(JsonElement structured) =>
        structured
            .GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();

    private static void AssertJsonEqual(JsonElement expected, JsonElement actual)
    {
        JsonNode? expectedNode = JsonNode.Parse(expected.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(actual.GetRawText());
        Assert.True(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"Expected {expectedNode?.ToJsonString()} but got {actualNode?.ToJsonString()}."
        );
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
