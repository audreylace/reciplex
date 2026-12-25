using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp.Gateway;

internal static class McpGatewayTestHelper
{
    public static Task<McpTestHost> StartPagingHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<PagingTestTools>()
        );

    public static Task<McpTestHost> StartScopeHostAsync(string[] scopes) =>
        McpTestHost.StartAsync(
            scopes: scopes,
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );

    public static Task<McpTestHost> StartBehaviorHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );

    public static async Task<CallToolResult> CallGatewayAsync(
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

    public static Task<CallToolResult> InvokeTargetAsync(
        McpTestClient client,
        string targetName,
        Dictionary<string, object?> targetArguments,
        CancellationToken cancellationToken = default
    ) =>
        CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = targetName,
                ["arguments"] = targetArguments,
            },
            cancellationToken
        );

    public static JsonElement GetStructured(CallToolResult result)
    {
        Assert.NotNull(result.StructuredContent);
        return result.StructuredContent.Value;
    }

    public static void AssertError(CallToolResult result, string expectedCode)
    {
        Assert.True(result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement error = structured.GetProperty("error");
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        Assert.Equal(structured.GetRawText(), textBlock.Text);
    }

    public static string[] ErrorEnvelopeShape(CallToolResult result)
    {
        JsonElement error = GetStructured(result).GetProperty("error");
        return error
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public static string[] ItemNames(JsonElement structured) =>
        structured
            .GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();

    public static void AssertJsonEqual(JsonElement expected, JsonElement actual)
    {
        JsonNode? expectedNode = JsonNode.Parse(expected.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(actual.GetRawText());
        Assert.True(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"Expected {expectedNode?.ToJsonString()} but got {actualNode?.ToJsonString()}."
        );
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
}
