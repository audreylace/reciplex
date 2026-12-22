using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Authorization;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpEndpointHttpTests
{
    private const string ProtocolVersion = "2026-07-28";
    private const string ProtocolVersionHeader = "MCP-Protocol-Version";
    private const string MethodHeader = "Mcp-Method";
    private const string NameHeader = "Mcp-Name";

    [Fact]
    public async Task Post_ToolsList_ReturnsEmptyToolList()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = await ReadJsonRpcAsync(response);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, json.GetProperty("id").GetInt32());
        Assert.Empty(json.GetProperty("result").GetProperty("tools").EnumerateArray());
    }

    [Fact]
    public async Task Post_ServerDiscover_ReturnsSupportedVersionAndToolsCapability()
    {
        await using TestHost host = await TestHost.StartAsync();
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
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Authorization = null;

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonContentType_ReturnsUnsupportedMediaType()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonAcceptHeader_ReturnsNotAcceptable()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    [Fact]
    public async Task Post_MismatchedOrigin_ReturnsForbidden()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("tools/list"), "tools/list");
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_MatchingOrigin_ReturnsJsonRpcResult()
    {
        await using TestHost host = await TestHost.StartAsync();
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
        await using TestHost host = await TestHost.StartAsync();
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
        await using TestHost host = await TestHost.StartAsync();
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
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("initialize"), "initialize");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement error = (await ReadJsonRpcAsync(response)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.MethodNotFound, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Post_CancelledNotification_ReturnsAccepted()
    {
        await using TestHost host = await TestHost.StartAsync();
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
    public async Task McpClient_CanDiscoverAndListTools()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpClient httpClient = new() { BaseAddress = host.Client.BaseAddress };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            "test-token"
        );
        HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(host.Client.BaseAddress!, McpEndpointExtensions.Path),
                TransportMode = HttpTransportMode.StreamableHttp,
                EnableStandaloneGetStream = false,
            },
            httpClient
        );

        await using McpClient client = await McpClient.CreateAsync(transport);

        IList<McpClientTool> tools = await client.ListToolsAsync();
        Assert.Empty(tools);
        Assert.NotNull(client.ServerCapabilities.Tools);
    }

    [Fact]
    public async Task ScopedTool_IsHiddenAndForbiddenWithoutScope()
    {
        await using TestHost host = await TestHost.StartAsync(registerScopedTool: true);

        using HttpRequestMessage listRequest = CreateRequest(
            RequestBody("tools/list"),
            "tools/list"
        );
        HttpResponseMessage listResponse = await host.Client.SendAsync(listRequest);

        JsonElement listResult = (await ReadJsonRpcAsync(listResponse)).GetProperty("result");
        Assert.Empty(listResult.GetProperty("tools").EnumerateArray());

        using HttpRequestMessage callRequest = CreateRequest(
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
        HttpResponseMessage callResponse = await host.Client.SendAsync(callRequest);

        JsonElement callError = (await ReadJsonRpcAsync(callResponse)).GetProperty("error");
        Assert.Equal((int)McpErrorCode.InvalidRequest, callError.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task ScopedTool_IsListedAndCallableWithScope()
    {
        await using TestHost host = await TestHost.StartAsync(
            registerScopedTool: true,
            scopes: [Scopes.BooksRead]
        );

        using HttpRequestMessage listRequest = CreateRequest(
            RequestBody("tools/list"),
            "tools/list"
        );
        HttpResponseMessage listResponse = await host.Client.SendAsync(listRequest);

        JsonElement listResult = (await ReadJsonRpcAsync(listResponse)).GetProperty("result");
        JsonElement tool = Assert.Single(listResult.GetProperty("tools").EnumerateArray());
        Assert.Equal("scoped_echo", tool.GetProperty("name").GetString());

        using HttpRequestMessage callRequest = CreateRequest(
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
        HttpResponseMessage callResponse = await host.Client.SendAsync(callRequest);

        JsonElement callResult = (await ReadJsonRpcAsync(callResponse)).GetProperty("result");
        Assert.False(callResult.TryGetProperty("isError", out _));
        Assert.Equal(
            "hello",
            Assert
                .Single(callResult.GetProperty("content").EnumerateArray())
                .GetProperty("text")
                .GetString()
        );
    }

    [Fact]
    public void RequireMcpScopeAttribute_CreatesRequirementForEachScope()
    {
        RequireMcpScopeAttribute attribute = new(Scopes.BooksRead, Scopes.UsersRead);

        IAuthorizationRequirement[] requirements = attribute.GetRequirements().ToArray();

        Assert.Equal(
            [Scopes.BooksRead, Scopes.UsersRead],
            requirements.Cast<McpScopeRequirement>().Select(requirement => requirement.Scope)
        );
    }

    [Fact]
    public async Task McpScopeAuthorizationHandler_RequiresEveryDeclaredScope()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        McpScopeRequirement write = new(Scopes.BooksWrite);
        ClaimsIdentity identity = new(
            [
                new Claim(JwtRegisteredClaimNames.Iss, "https://issuer.test"),
                new Claim(JwtRegisteredClaimNames.Sub, "test-subject"),
                new Claim(Scopes.ClaimType, Scopes.BooksRead),
            ],
            "Test"
        );
        AuthorizationHandlerContext context = new(
            [read, write],
            new ClaimsPrincipal(identity),
            resource: null
        );

        await new McpScopeAuthorizationHandler().HandleAsync(context);

        Assert.Equal([write], context.PendingRequirements);
        Assert.DoesNotContain(read, context.PendingRequirements);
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

    [McpServerToolType]
    private sealed class ScopedTestTools
    {
        [McpServerTool(Name = "scoped_echo")]
        [RequireMcpScope(Scopes.BooksRead)]
        public static string Echo(string value) => value;
    }

    private sealed class TestHost : IAsyncDisposable
    {
        private const string AuthenticationScheme = "Test";
        private readonly WebApplication _app;

        private TestHost(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public HttpClient Client { get; }

        public static async Task<TestHost> StartAsync(
            bool registerScopedTool = false,
            string[]? scopes = null
        )
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(
                new WebApplicationOptions { EnvironmentName = Environments.Development }
            );
            builder.Logging.ClearProviders();
            builder
                .Services.AddAuthentication(AuthenticationScheme)
                .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                    AuthenticationScheme,
                    options => options.Scopes = scopes ?? []
                );
            IMcpServerBuilder mcp = builder.Services.AddReciplexMcp();
            if (registerScopedTool)
            {
                mcp.WithTools<ScopedTestTools>();
            }

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapReciplexMcp();
            app.Urls.Add("http://127.0.0.1:0");

            await app.StartAsync();

            IServer server = app.Services.GetRequiredService<IServer>();
            string address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            HttpClient client = new() { BaseAddress = new Uri(address) };
            return new TestHost(app, client);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class TestAuthenticationOptions : AuthenticationSchemeOptions
    {
        public string[] Scopes { get; set; } = [];
    }

    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<TestAuthenticationOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : AuthenticationHandler<TestAuthenticationOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("Authorization"))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims =
            [
                new(JwtRegisteredClaimNames.Iss, "https://issuer.test"),
                new(JwtRegisteredClaimNames.Sub, "test-subject"),
            ];
            claims.AddRange(Options.Scopes.Select(scope => new Claim(Scopes.ClaimType, scope)));
            ClaimsIdentity identity = new(claims, Scheme.Name);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
