using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Search;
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
        "\"; DROP TABLE mcp_tools; --",
        "' OR '1'='1",
        "' OR 1=1 --",
        "\" OR 1=1 --",
        "') OR ('1'='1",
        "list_books' UNION SELECT name FROM mcp_tools --",
        "list_books\" UNION SELECT name FROM mcp_tools --",
        "list_books'); DELETE FROM mcp_tools; --",
        "list_books\") ; DELETE FROM mcp_tools; --",
        "mcp_tools_fts MATCH",
        "NEAR(list_books, delete)",
        "\"list_books\" OR \"delete_recipe\"",
        "list_books AND (DROP TABLE x)",
        "list_books NOT delete",
        "list_books*",
        "list_books^",
        "list_books:name",
        "{name}: list_books",
        "--",
        "/* comment */",
        "/*",
        "'||(SELECT sqlite_version())||'",
        "1; SELECT * FROM mcp_tools",
        "\u0000",
        "list_books\u0000' OR 1=1 --",
        "'; ATTACH DATABASE '/tmp/pwn.db' AS pwn; --",
        "'; PRAGMA foreign_keys=OFF; --",
        new string('a', 200),
        new string('\'', 200),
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
            Assert.Equal(
                JsonValueKind.Array,
                structured.GetProperty("matches").ValueKind
            );
        }

        CallToolResult sanity = await CallGatewayAsync(
            client,
            GatewayTools.ToolNames.SearchTools,
            new Dictionary<string, object?> { ["query"] = "list_books" }
        );
        Assert.NotEqual(true, sanity.IsError);
        Assert.Equal(
            BooksTools.ToolNames.ListBooks,
            GetStructured(sanity).GetProperty("matches")[0].GetProperty("name").GetString()
        );
    }

    [Fact]
    public async Task SearchToolsAsync_InjectionPayloadAsCategory_ReturnsValidationError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        foreach (string payload in InjectionPayloads)
        {
            CallToolResult result = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.SearchTools,
                new Dictionary<string, object?> { ["category"] = payload }
            );

            AssertError(result, McpToolException.ValidationErrorCode);
        }
    }

    [Fact]
    public async Task SearchToolsAsync_InjectionPayloadAsUnknownArgument_ReturnsValidationError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        await using McpTestClient client = await host.ConnectAsync();

        foreach (string payload in InjectionPayloads)
        {
            CallToolResult result = await CallGatewayAsync(
                client,
                GatewayTools.ToolNames.SearchTools,
                new Dictionary<string, object?> { [payload] = payload }
            );

            AssertError(result, McpToolException.ValidationErrorCode);
        }
    }

    [Fact]
    public async Task SearchIndex_RandomizedQueries_NeverThrowOrLeakUnpermittedNames()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(scopes: [Scopes.BooksRead]);
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();
        McpToolSearchIndex searchIndex = host.Services.GetRequiredService<McpToolSearchIndex>();
        string[] permittedNames = [.. catalog.Entries.Select(static entry => entry.Name)];
        HashSet<string> permittedSet = [.. permittedNames];
        Random random = new(123456);
        string alphabet =
            "abcXYZ019 _-'\"/\\;:*()[]{}|&!?%$,.=+<>~`^\r\n\t\u0000éß中🌟";

        for (int i = 0; i < 1000; i++)
        {
            int length = random.Next(0, 201);
            StringBuilder builder = new(length);
            for (int j = 0; j < length; j++)
            {
                builder.Append(alphabet[random.Next(alphabet.Length)]);
            }

            IReadOnlyList<string> results = await searchIndex.SearchAsync(
                builder.ToString(),
                permittedNames
            );
            Assert.All(results, name => Assert.Contains(name, permittedSet));
        }
    }
}
