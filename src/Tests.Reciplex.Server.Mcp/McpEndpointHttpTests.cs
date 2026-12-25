using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpEndpointHttpTests
{
    private const string ProtocolVersion = "2026-07-28";
    private const string ProtocolVersionHeader = "MCP-Protocol-Version";
    private const string MethodHeader = "Mcp-Method";
    private const string NameHeader = "Mcp-Name";

    [Fact]
    public async Task Post_ToolsList_ReturnsGatewayToolList()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = await ReadJsonRpcAsync(response);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, json.GetProperty("id").GetInt32());
        string[] names = json.GetProperty("result")
            .GetProperty("tools")
            .EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal(
            [
                GatewayTools.ToolNames.GetTool,
                GatewayTools.ToolNames.InvokeTool,
                GatewayTools.ToolNames.ListTools,
            ],
            names
        );
    }

    [Fact]
    public async Task Post_ServerDiscover_ReturnsSupportedVersionAndToolsCapability()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody("server/discover"),
            "server/discover"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = (await ReadJsonRpcAsync(response)).GetProperty("result");
        JsonElement version = Assert.Single(
            result.GetProperty("supportedVersions").EnumerateArray()
        );
        Assert.Equal(ProtocolVersion, version.GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task Post_WithoutAuthentication_ReturnsUnauthorized()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Authorization = null;

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_CookieAuthenticationOnly_ReturnsUnauthorized()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.Api, Scopes.BooksRead]
        );
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Authorization = null;
        request.Headers.TryAddWithoutValidation("Cookie", "test-session=1");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_ApiScopeBearerWithoutMcpScope_ReturnsForbidden()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.Api, Scopes.BooksRead],
            includeMcpScope: false
        );
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonContentType_ReturnsUnsupportedMediaType()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonAcceptHeader_ReturnsNotAcceptable()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    [Fact]
    public async Task Post_MismatchedOrigin_ReturnsForbidden()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_MatchingOrigin_ReturnsJsonRpcResult()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.TryAddWithoutValidation(
            "Origin",
            host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority)
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Post_MismatchedMethodHeader_ReturnsHeaderMismatchError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody("tools/list"),
            "tools/list",
            methodHeader: "tools/call"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement error = (await ReadJsonRpcAsync(response)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.HeaderMismatch, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Post_ToolsCallWithMatchingNameHeader_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(
                "tools/call",
                configureParams: parameters => parameters["name"] = "missing_tool"
            ),
            "tools/call",
            nameHeader: "missing_tool"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement error = (await ReadJsonRpcAsync(response)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.InvalidParams, error.GetProperty("code").GetInt32());
        Assert.Equal("Unknown tool: 'missing_tool'", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Post_InitializeMethod_ReturnsNotFound()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("initialize"), "initialize");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement error = (await ReadJsonRpcAsync(response)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.MethodNotFound, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Post_CancelledNotification_ReturnsAccepted()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(
                "notifications/cancelled",
                id: null,
                includeMeta: false,
                configureParams: parameters => parameters["requestId"] = 1
            ),
            "notifications/cancelled"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task ConnectAsync_McpClient_AdvertisesToolsCapability()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        await using McpTestClient client = await host.ConnectAsync();

        Assert.NotNull(client.Client.ServerCapabilities.Tools);
    }

    [Fact]
    public async Task ListToolsAsync_McpClient_ReturnsGatewayTools()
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
    }

    [Fact]
    public async Task Post_ToolsListWithScopedTool_DoesNotListHiddenTool()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(configureMcp: mcp =>
            mcp.WithTools<ScopedTestTools>()
        );
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        JsonElement listResult = (await ReadJsonRpcAsync(response)).GetProperty("result");
        string[] names = listResult
            .GetProperty("tools")
            .EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .ToArray();
        Assert.DoesNotContain("scoped_echo", names);
    }

    [Fact]
    public async Task Post_ToolsCallHiddenToolWithoutScope_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(configureMcp: mcp =>
            mcp.WithTools<ScopedTestTools>()
        );
        using HttpRequestMessage request = CreateRequest(
            RequestBody(
                "tools/call",
                configureParams: parameters =>
                {
                    parameters["name"] = "scoped_echo";
                    parameters["arguments"] = new JsonObject { ["value"] = "hello" };
                }
            ),
            "tools/call",
            nameHeader: "scoped_echo"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        JsonElement callError = (await ReadJsonRpcAsync(response)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.InvalidParams, callError.GetProperty("code").GetInt32());
        Assert.Equal("Unknown tool: 'scoped_echo'", callError.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ListToolsAsync_ScopedToolWithScope_DoesNotListHiddenTool()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopedTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        IList<McpClientTool> tools = await client.Client.ListToolsAsync();

        Assert.DoesNotContain(tools, tool => tool.Name == "scoped_echo");
    }

    [Fact]
    public async Task CallToolAsync_HiddenToolWithScope_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopedTestTools>()
        );
        await using McpTestClient client = await host.ConnectAsync();

        McpProtocolException exception = await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await client.Client.CallToolAsync(
                "scoped_echo",
                new Dictionary<string, object?> { ["value"] = "hello" }
            )
        );

        Assert.Equal(McpErrorCode.InvalidParams, exception.ErrorCode);
    }

    private static HttpRequestMessage CreateRequest(
        string body,
        string method,
        string? protocolVersionHeader = ProtocolVersion,
        string? methodHeader = null,
        string? nameHeader = null
    )
    {
        HttpRequestMessage request = new(HttpMethod.Post, McpEndpointExtensions.Path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.TryAddWithoutValidation(MethodHeader, methodHeader ?? method);

        if (protocolVersionHeader is not null)
        {
            request.Headers.TryAddWithoutValidation(ProtocolVersionHeader, protocolVersionHeader);
        }

        if (nameHeader is not null)
        {
            request.Headers.TryAddWithoutValidation(NameHeader, nameHeader);
        }

        return request;
    }

    private static string RequestBody(
        string method,
        int? id = 1,
        bool includeMeta = true,
        Action<JsonObject>? configureParams = null
    )
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["method"] = method };
        if (id is { } idValue)
        {
            request["id"] = JsonValue.Create(idValue);
        }

        JsonObject parameters = new();
        if (includeMeta)
        {
            parameters["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol/protocolVersion"] = ProtocolVersion,
                ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
            };
        }

        configureParams?.Invoke(parameters);
        request["params"] = parameters;

        return request.ToJsonString();
    }

    private static async Task<JsonElement> ReadJsonRpcAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        if (
            string.Equals(
                response.Content.Headers.ContentType?.MediaType,
                "text/event-stream",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            string? data = body.Split('\n')
                .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line["data:".Length..].Trim())
                .FirstOrDefault(payload => payload.StartsWith('{'));
            Assert.NotNull(data);
            return JsonElement.Parse(data);
        }

        return JsonElement.Parse(body);
    }
}
