using System.Text.Json;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;
using static Tests.Reciplex.Server.Mcp.Gateway.McpGatewayTestHelper;

namespace Tests.Reciplex.Server.Mcp.Gateway;

public sealed class InvokeToolToolTests
{
    [Fact]
    public async Task InvokeToolAsync_WithReadScope_InvokesReadableScopedTool()
    {
        await using McpTestHost host = await StartScopeHostAsync([Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await CallGatewayAsync(
            client,
            InvokeToolTool.ToolName,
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
            InvokeToolTool.ToolName,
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
            InvokeToolTool.ToolName,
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
            InvokeToolTool.ToolName,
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
            InvokeToolTool.ToolName,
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
            InvokeToolTool.ToolName,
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
    public async Task InvokeToolAsync_CancelledCall_PropagatesOperationCanceledException()
    {
        await using McpTestHost host = await StartBehaviorHostAsync();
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
}
