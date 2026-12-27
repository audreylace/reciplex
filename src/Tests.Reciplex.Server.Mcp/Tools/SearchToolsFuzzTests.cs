using System.Text.Json;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Tools;

public sealed class SearchToolsFuzzTests
{
    private static readonly string[] InjectionPayloads =
    [
        "'",
        "\"",
        "'; DROP TABLE mcp_tools; --",
        "' OR '1'='1",
        "list_books' UNION SELECT name FROM mcp_tools --",
        "mcp_tools_fts MATCH",
        "NEAR(list_books, delete)",
        "\"list_books\" OR \"delete_recipe\"",
        "list_books\u0000' OR 1=1 --",
        "'; ATTACH DATABASE '/tmp/pwn.db' AS pwn; --",
    ];

    [Fact]
    public async Task SearchToolsAsync_InjectionPayloads_ReturnResultsWithoutServerErrors()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        foreach (string payload in InjectionPayloads)
        {
            CallToolResult result = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.SearchTools,
                new Dictionary<string, object?> { ["query"] = payload }
            );

            Assert.NotEqual(true, result.IsError);
            JsonElement structured = GetStructured(result);
            Assert.Equal("matches", structured.GetProperty("mode").GetString());
            Assert.Equal(JsonValueKind.Array, structured.GetProperty("matches").ValueKind);
        }

        CallToolResult sanity = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "list_books" }
        );
        Assert.NotEqual(true, sanity.IsError);
        Assert.Contains(
            BooksTools.ToolNames.ListBooks,
            GetStructured(sanity)
                .GetProperty("matches")
                .EnumerateArray()
                .Select(match => match.GetProperty("name").GetString())
        );
    }
}
