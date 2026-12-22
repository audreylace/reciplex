using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Controllers;

namespace Tests.Reciplex.Server.Mcp.Controllers;

public sealed class McpControllerHttpTests
{
    private const string ProtocolVersion = McpProtocol.Version;
    private const string ProtocolVersionHeader = "MCP-Protocol-Version";
    private const string MethodHeader = "Mcp-Method";
    private const string NameHeader = "Mcp-Name";

    [Fact]
    public async Task Post_ToolsList_ReturnsJsonRpcResult()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        JsonElement json = await ReadJsonAsync(response);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, json.GetProperty("id").GetInt32());
        Assert.Empty(json.GetProperty("result").GetProperty("tools").EnumerateArray());
    }

    [Fact]
    public async Task Post_ServerDiscover_ReturnsSupportedVersions()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ServerDiscover),
            McpMethods.ServerDiscover
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = (await ReadJsonAsync(response)).GetProperty("result");
        JsonElement version = Assert.Single(
            result.GetProperty("supportedVersions").EnumerateArray()
        );
        Assert.Equal(ProtocolVersion, version.GetString());
    }

    [Fact]
    public async Task Post_WithoutAuthentication_ReturnsUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );
        request.Headers.Authorization = null;

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonContentType_ReturnsUnsupportedMediaType()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );
        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Post_NonJsonAcceptHeader_ReturnsNotAcceptable()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("text/plain");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    [Fact]
    public async Task Post_MismatchedOrigin_ReturnsForbidden()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_MatchingOrigin_ReturnsJsonRpcResult()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList
        );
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
            RequestBody(McpMethods.ToolsList),
            McpMethods.ToolsList,
            methodHeader: McpMethods.ToolsCall
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement error = (await ReadJsonAsync(response)).GetProperty("error");
        Assert.Equal(McpErrorCodes.HeaderMismatch, error.GetProperty("code").GetInt32());
        Assert.Equal("Header mismatch", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Post_ToolsCallWithMatchingNameHeader_ReturnsUnknownToolError()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "missing_tool"
            ),
            McpMethods.ToolsCall,
            nameHeader: "missing_tool"
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement error = (await ReadJsonAsync(response)).GetProperty("error");
        Assert.Equal(McpErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
        Assert.Equal("Unknown tool: missing_tool", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Post_UnregisteredMethod_ReturnsNotFound()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(RequestBody("initialize"), "initialize");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement error = (await ReadJsonAsync(response)).GetProperty("error");
        Assert.Equal(McpErrorCodes.MethodNotFound, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Post_CancelledNotification_ReturnsAccepted()
    {
        await using TestHost host = await TestHost.StartAsync();
        using HttpRequestMessage request = CreateRequest(
            RequestBody(
                McpMethods.CancelledNotification,
                id: null,
                includeMeta: false,
                configureParams: parameters => parameters["requestId"] = 1
            ),
            McpMethods.CancelledNotification
        );

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static HttpRequestMessage CreateRequest(
        string body,
        string method,
        string? protocolVersionHeader = ProtocolVersion,
        string? methodHeader = null,
        string? nameHeader = null
    )
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/mcp")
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
                ["io.modelcontextprotocol/protocolVersion"] = McpProtocol.Version,
                ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
            };
        }

        configureParams?.Invoke(parameters);
        request["params"] = parameters;

        return request.ToJsonString();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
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

        public static async Task<TestHost> StartAsync()
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(
                new WebApplicationOptions { EnvironmentName = Environments.Development }
            );
            builder.Logging.ClearProviders();
            builder
                .Services.AddAuthentication(AuthenticationScheme)
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    AuthenticationScheme,
                    _ => { }
                );
            builder.Services.AddAuthorization();
            builder.Services.AddControllers().AddApplicationPart(typeof(McpController).Assembly);
            builder.Services.AddMcpCommandHandlers();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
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

    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("Authorization"))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsIdentity identity = new([new Claim(ClaimTypes.Name, "test-user")], Scheme.Name);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
