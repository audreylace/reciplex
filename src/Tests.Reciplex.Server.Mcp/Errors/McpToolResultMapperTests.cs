using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;

namespace Tests.Reciplex.Server.Mcp.Errors;

public sealed class McpToolResultMapperTests
{
    [Fact]
    public async Task ExecuteAsync_SuccessfulAction_ReturnsActionResult()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        CallToolResult expected = new()
        {
            StructuredContent = JsonSerializer.SerializeToElement(new { value = "ok" }),
        };

        CallToolResult result = await mapper.ExecuteAsync(
            () => ValueTask.FromResult(expected),
            "test_tool",
            CancellationToken.None
        );

        Assert.Same(expected, result);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_McpToolException_ReturnsStructuredErrorWithDetails()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);

        CallToolResult result = await mapper.ExecuteAsync(
            () =>
                throw new McpToolException(
                    "not_found",
                    "Target was not found.",
                    new JsonObject { ["resource"] = "book" }
                ),
            "test_tool",
            CancellationToken.None
        );

        Assert.True(result.IsError);
        JsonElement error = GetError(result);
        Assert.Equal("not_found", error.GetProperty("code").GetString());
        Assert.Equal("Target was not found.", error.GetProperty("message").GetString());
        Assert.Equal("book", error.GetProperty("details").GetProperty("resource").GetString());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_McpToolExceptionWithoutDetails_OmitsDetailsProperty()
    {
        McpToolResultMapper mapper = new(new RecordingLogger<McpToolResultMapper>());

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw McpToolException.NotFound("Missing."),
            "test_tool",
            CancellationToken.None
        );

        Assert.True(result.IsError);
        JsonElement error = GetError(result);
        Assert.False(error.TryGetProperty("details", out _));
        Assert.Equal(
            ["code", "message"],
            error.EnumerateObject().Select(property => property.Name).ToArray()
        );
    }

    [Fact]
    public async Task ExecuteAsync_CancelledTokenAndOperationCanceledException_Rethrows()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        OperationCanceledException expected = new(cancellation.Token);

        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            async () =>
                await mapper.ExecuteAsync(() => throw expected, "test_tool", cancellation.Token)
        );

        Assert.Same(expected, exception);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_NonCancelledTokenAndOperationCanceledException_MapsInternalError()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        OperationCanceledException thrown = new("Operation cancelled.");

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw thrown,
            "cancel_tool",
            CancellationToken.None
        );

        Assert.True(result.IsError);
        Assert.Equal(
            McpToolException.InternalErrorCode,
            GetError(result).GetProperty("code").GetString()
        );
        LoggedEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
        Assert.Contains("cancel_tool", entry.Message);
    }

    [Fact]
    public async Task ExecuteAsync_JsonException_ReturnsValidationArgumentsErrorWithoutLogging()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw new JsonException("Invalid JSON."),
            "test_tool",
            CancellationToken.None
        );

        AssertValidationArgumentsError(result, logger);
    }

    [Theory]
    [InlineData("arguments")]
    [InlineData("arguments.Services")]
    public async Task ExecuteAsync_BindingArgumentException_ReturnsValidationArgumentsError(
        string parameterName
    )
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw new ArgumentException("Binding failed.", parameterName),
            "test_tool",
            CancellationToken.None
        );

        AssertValidationArgumentsError(result, logger);
    }

    [Theory]
    [InlineData("other")]
    [InlineData(null)]
    public async Task ExecuteAsync_NonBindingArgumentException_ReturnsInternalErrorAndLogs(
        string? parameterName
    )
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        ArgumentException thrown = parameterName is null
            ? new ArgumentException("Not binding.")
            : new ArgumentException("Not binding.", parameterName);

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw thrown,
            "test_tool",
            CancellationToken.None
        );

        Assert.True(result.IsError);
        Assert.Equal(
            McpToolException.InternalErrorCode,
            GetError(result).GetProperty("code").GetString()
        );
        Assert.DoesNotContain("Not binding.", GetError(result).GetRawText());
        LoggedEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
    }

    [Fact]
    public async Task ExecuteAsync_McpProtocolException_Rethrows()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        McpProtocolException thrown = new("Protocol failed.", McpErrorCode.InvalidParams);

        McpProtocolException exception = await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await mapper.ExecuteAsync(() => throw thrown, "test_tool", CancellationToken.None)
        );

        Assert.Same(thrown, exception);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_InputRequiredException_Rethrows()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        InputRequiredException thrown = new(new Dictionary<string, InputRequest>(), "state");

        InputRequiredException exception = await Assert.ThrowsAsync<InputRequiredException>(
            async () =>
                await mapper.ExecuteAsync(() => throw thrown, "test_tool", CancellationToken.None)
        );

        Assert.Same(thrown, exception);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_UnexpectedException_ReturnsSanitizedInternalErrorAndLogs()
    {
        RecordingLogger<McpToolResultMapper> logger = new();
        McpToolResultMapper mapper = new(logger);
        InvalidOperationException thrown = new("secret internal detail");

        CallToolResult result = await mapper.ExecuteAsync(
            () => throw thrown,
            "unexpected_tool",
            CancellationToken.None
        );

        Assert.True(result.IsError);
        JsonElement error = GetError(result);
        Assert.Equal(McpToolException.InternalErrorCode, error.GetProperty("code").GetString());
        Assert.Equal("An unexpected error occurred.", error.GetProperty("message").GetString());
        Assert.False(error.TryGetProperty("details", out _));
        Assert.DoesNotContain(
            "secret internal detail",
            result.StructuredContent!.Value.GetRawText()
        );
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        Assert.DoesNotContain("secret internal detail", textBlock.Text);
        LoggedEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
        Assert.Contains("unexpected_tool", entry.Message);
    }

    private static void AssertValidationArgumentsError(
        CallToolResult result,
        RecordingLogger<McpToolResultMapper> logger
    )
    {
        Assert.True(result.IsError);
        JsonElement error = GetError(result);
        Assert.Equal(McpToolException.ValidationErrorCode, error.GetProperty("code").GetString());
        Assert.Equal("Invalid arguments.", error.GetProperty("message").GetString());
        JsonElement details = error.GetProperty("details");
        Assert.Equal("arguments", details.GetProperty("field").GetString());
        Assert.Equal("Invalid arguments.", details.GetProperty("message").GetString());
        Assert.Empty(logger.Entries);
    }

    private static JsonElement GetError(CallToolResult result)
    {
        Assert.NotNull(result.StructuredContent);
        JsonElement error = result.StructuredContent.Value.GetProperty("error");
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        Assert.Equal(result.StructuredContent.Value.GetRawText(), textBlock.Text);
        return error;
    }
}
