using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Gateway;

namespace Tests.Reciplex.Server.Mcp;

public sealed record EchoResult(string Value);

public sealed record ValidateResult(string Value, int Count);

public sealed record ContextResult(
    string? ToolName,
    string? Subject,
    string Marker,
    string? JsonRpcMethod,
    bool HasServer,
    bool CanBeCanceled
);

public sealed record ScopeResult(string Value);

[McpServerToolType]
internal sealed class ScopedTestTools
{
    [McpServerTool(Name = "scoped_echo", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Echo a scoped value.")]
    [Description("Echo a scoped value.")]
    public static string Echo([Description("The value to echo.")] string value) => value;
}

[McpServerToolType]
internal sealed class PagingTestTools
{
    [McpServerTool(Name = "p_alpha", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Alpha paging tool.")]
    [Description("Alpha paging tool.")]
    public static EchoResult PAlpha() => new("alpha");

    [McpServerTool(Name = "p_beta", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Beta paging tool.")]
    [Description("Beta paging tool.")]
    public static EchoResult PBeta() => new("beta");

    [McpServerTool(Name = "p_delta", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Recipes, Summary = "Delta paging tool.")]
    [Description("Delta paging tool.")]
    public static EchoResult PDelta() => new("delta");

    [McpServerTool(Name = "p_epsilon", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Discovery, Summary = "Epsilon paging tool.")]
    [Description("Epsilon paging tool.")]
    public static EchoResult PEpsilon() => new("epsilon");

    [McpServerTool(Name = "p_gamma", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Recipes, Summary = "Gamma paging tool.")]
    [Description("Gamma paging tool.")]
    public static EchoResult PGamma() => new("gamma");

    [McpServerTool(Name = "p_zeta", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.ShareRequestsRead)]
    [McpToolMetadata(Category = McpToolCategories.Sharing, Summary = "Zeta paging tool.")]
    [Description("Zeta paging tool.")]
    public static EchoResult PZeta() => new("zeta");
}

[McpServerToolType]
internal sealed class ScopeTestTools
{
    [McpServerTool(Name = "book_read", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Read books.")]
    [Description("Read books.")]
    public static ScopeResult BookRead() => new("read");

    [McpServerTool(Name = "book_write", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksWrite)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Write books.")]
    [Description("Write books.")]
    public static ScopeResult BookWrite() => new("write");

    [McpServerTool(Name = "book_dual", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Read and write books.")]
    [Description("Read and write books.")]
    public static ScopeResult BookDual() => new("dual");

    [McpServerTool(Name = "book_read_secret", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksWrite)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Secret book tool.")]
    [Description("Secret book tool.")]
    public static ScopeResult BookReadSecret() => new("secret");

    [McpServerTool(Name = "share_read", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.ShareRequestsRead)]
    [McpToolMetadata(Category = McpToolCategories.Sharing, Summary = "Read sharing.")]
    [Description("Read sharing.")]
    public static ScopeResult ShareRead() => new("share");
}

[McpServerToolType]
internal sealed class GatewayBehaviorTestTools
{
    [McpServerTool(Name = "validate_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Validated target.")]
    [Description("Validated target.")]
    public static ValidateResult ValidateTarget(
        [Description("Required value.")] string value,
        [Description("Optional count.")] int count = 1
    ) => new(value, count);

    [McpServerTool(Name = "dto_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "DTO target.")]
    [Description("DTO target.")]
    public static EchoResult DtoTarget(TargetDto input) => new(input.Value);

    [McpServerTool(Name = "passthrough_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Pass-through target.")]
    [Description("Pass-through target.")]
    public static CallToolResult PassthroughTarget(
        [Description("Mode.")] string mode,
        [Description("Value.")] string value
    )
    {
        if (string.Equals(mode, "error", StringComparison.Ordinal))
        {
            return new CallToolResult
            {
                IsError = true,
                StructuredContent = JsonSerializer.SerializeToElement(
                    new JsonObject { ["reason"] = "custom" }
                ),
                Content = [new TextContentBlock { Text = "custom-error-text" }],
            };
        }

        return new CallToolResult
        {
            IsError = false,
            StructuredContent = JsonSerializer.SerializeToElement(
                new JsonObject { ["echoed"] = value }
            ),
            Content =
            [
                new TextContentBlock { Text = $"custom:{value}" },
                new TextContentBlock { Text = "second-block" },
            ],
        };
    }

    [McpServerTool(Name = "error_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Error target.")]
    [Description("Error target.")]
    public static string ErrorTarget() =>
        throw new McpToolException(
            "not_found",
            "Target was not found.",
            new JsonObject { ["resource"] = "book" }
        );

    [McpServerTool(Name = "unexpected_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Unexpected error target.")]
    [Description("Unexpected error target.")]
    public static string UnexpectedTarget() =>
        throw new InvalidOperationException("secret internal detail");

    [McpServerTool(Name = "cancel_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Cancellation target.")]
    [Description("Cancellation target.")]
    public static async Task<string> CancelTarget(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return "never";
    }

    [McpServerTool(Name = "context_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Context target.")]
    [Description("Context target.")]
    public static ContextResult ContextTarget(
        RequestContext<CallToolRequestParams> context,
        ClaimsPrincipal user,
        McpTestMarkerService markerService,
        [Description("Optional marker.")] string marker = "default",
        CancellationToken cancellationToken = default
    ) =>
        new(
            context.Params?.Name,
            user.FindFirst("sub")?.Value,
            markerService.Value,
            context.JsonRpcRequest.Method,
            context.Server is not null,
            cancellationToken.CanBeCanceled
        );
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class TargetDto
{
    [JsonPropertyName("value")]
    public required string Value { get; init; }
}

[McpServerToolType]
internal sealed class MissingMetadataTools
{
    [McpServerTool(Name = "no_metadata")]
    [RequireMcpScope(Scopes.BooksRead)]
    public static string NoMetadata() => "x";
}

[McpServerToolType]
internal sealed class MissingScopeTools
{
    [McpServerTool(Name = "no_scope")]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Missing scope.")]
    public static string NoScope() => "x";
}

[McpServerToolType]
internal sealed class DuplicateToolNamesTools
{
    [McpServerTool(Name = "duplicate_tool")]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Duplicate one.")]
    public static string First() => "one";

    [McpServerTool(Name = "duplicate_tool")]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Duplicate two.")]
    public static string Second() => "two";
}

[McpServerToolType]
internal sealed class GatewayCollisionTools
{
    [McpServerTool(Name = McpGatewayTools.ListToolsName)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = McpToolCategories.Books, Summary = "Collision.")]
    public static string ListTools() => "x";
}

[McpServerToolType]
internal sealed class UnknownCategoryTools
{
    [McpServerTool(Name = "unknown_category")]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolMetadata(Category = "not-a-category", Summary = "Unknown category.")]
    public static string UnknownCategory() => "x";
}
