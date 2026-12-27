using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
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
    private const string RealJwtAuthority = "https://issuer.test";
    private const string RealJwtAudience = "https://reciplex.test/api/v1/mcp";
    private static readonly RsaSecurityKey RealJwtSigningKey = CreateRealJwtSigningKey();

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
    public async Task Post_MultipleMatchingOrigins_ReturnsForbidden()
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        string origin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);
        request.Headers.TryAddWithoutValidation("Origin", [origin, origin]);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("userinfo")]
    [InlineData("path")]
    [InlineData("query")]
    [InlineData("fragment")]
    [InlineData("scheme")]
    [InlineData("port")]
    public async Task Post_DisallowedOrigin_ReturnsForbidden(string kind)
    {
        await using McpTestHost host = await McpTestHost.StartAsync();
        Uri baseAddress = host.Client.BaseAddress!;
        string authority = baseAddress.GetLeftPart(UriPartial.Authority);
        string origin = kind switch
        {
            "malformed" => "not-an-origin",
            "userinfo" => $"http://user:pass@127.0.0.1:{baseAddress.Port}",
            "path" => $"{authority}/path",
            "query" => $"{authority}/?x=1",
            "fragment" => $"{authority}/#fragment",
            "scheme" => $"https://{baseAddress.Authority}",
            "port" => $"http://127.0.0.1:{baseAddress.Port + 1}",
            _ => throw new InvalidOperationException("Unexpected origin kind."),
        };
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_ForwardedHeadersWithMatchingOrigin_ReturnsJsonRpcResult()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(trustForwardedHeaders: true);
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.TryAddWithoutValidation("Origin", "https://recipes.example");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Host", "recipes.example");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = await ReadJsonRpcAsync(response);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.True(json.GetProperty("result").TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task Post_WithJwtDisabledAndBearerToken_ReturnsUnauthorized()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(enableJwt: false);
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_WithJwtBearerSchemeUnregistered_ReturnsUnauthorized()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(registerJwtBearerScheme: false);
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_RealJwtValidToken_ReturnsJsonRpcResult()
    {
        await using McpTestHost host = await StartRealJwtHostAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateRealJwtToken()
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = await ReadJsonRpcAsync(response);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.True(json.GetProperty("result").TryGetProperty("tools", out _));
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("expired")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    public async Task Post_RealJwtInvalidToken_ReturnsUnauthorized(string kind)
    {
        await using McpTestHost host = await StartRealJwtHostAsync();
        string token = kind switch
        {
            "malformed" => "not-a-jwt",
            "expired" => CreateRealJwtToken(expires: DateTime.UtcNow.AddMinutes(-5)),
            "wrong-issuer" => CreateRealJwtToken(issuer: "https://wrong-issuer.test"),
            "wrong-audience" => CreateRealJwtToken(audience: "https://wrong-audience.test"),
            _ => throw new InvalidOperationException("Unexpected token kind."),
        };
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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
    public async Task Post_ToolsListWithWorkflowTools_ExposesOnlyGatewayToolsAtTopLevel()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopedTestTools>()
        );
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        JsonElement listResult = (await ReadJsonRpcAsync(response)).GetProperty("result");
        string[] names = listResult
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
    public async Task Post_ToolsCallWorkflowToolAtTopLevel_ReturnsUnknownToolError()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopedTestTools>()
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
    public async Task ListToolsAsync_WithScopedTool_ExposesOnlyGatewayToolsAtTopLevel()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopedTestTools>()
        );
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
    public async Task CallToolAsync_WorkflowToolAtTopLevel_ReturnsUnknownToolError()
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

    private static Task<McpTestHost> StartRealJwtHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            useRealJwtBearer: true,
            configureJwtBearer: ConfigureRealJwtBearer
        );

    private static void ConfigureRealJwtBearer(JwtBearerOptions options)
    {
        OpenIdConnectConfiguration configuration = new() { Issuer = RealJwtAuthority };
        configuration.SigningKeys.Add(RealJwtSigningKey);
        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
            configuration
        );
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = RealJwtAuthority,
            ValidateAudience = true,
            ValidAudience = RealJwtAudience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = ["RS256"],
            AuthenticationType = JwtBearerDefaults.AuthenticationScheme,
        };
    }

    private static string CreateRealJwtToken(
        string issuer = RealJwtAuthority,
        string audience = RealJwtAudience,
        DateTime? expires = null
    )
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, "alice"),
            new(Scopes.ClaimType, Scopes.Mcp),
            new(Scopes.ClaimType, Scopes.BooksRead),
        ];
        JwtPayload payload = new(
            issuer,
            audience,
            claims,
            notBefore: null,
            expires: expires ?? DateTime.UtcNow.AddMinutes(5)
        );
        SigningCredentials credentials = new(RealJwtSigningKey, SecurityAlgorithms.RsaSha256);
        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(new JwtHeader(credentials), payload)
        );
    }

    private static RsaSecurityKey CreateRealJwtSigningKey()
    {
        return new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" };
    }
}
