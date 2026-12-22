using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Controllers;
using Reciplex.Server.Mcp.Handlers;
using Reciplex.Server.Mcp.Models;

namespace Tests.Reciplex.Server.Mcp.Controllers;

public sealed class McpControllerTests
{
    private const string ProtocolVersion = McpProtocol.Version;
    private const string ProtocolVersionHeader = "MCP-Protocol-Version";
    private const string MethodHeader = "Mcp-Method";
    private const string NameHeader = "Mcp-Name";
    private const string SessionIdHeader = "Mcp-Session-Id";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [Fact]
    public async Task Post_InvalidJson_ReturnsParseError()
    {
        McpController controller = CreateController("{ invalid");

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        AssertError(json, McpErrorCodes.ParseError, "Parse error");
        Assert.Equal(JsonValueKind.Null, json.GetProperty("id").ValueKind);
    }

    [Fact]
    public async Task Post_InvalidJsonMissingProtocolVersionHeader_ReturnsHeaderMismatch()
    {
        McpController controller = CreateController("{ invalid", protocolVersionHeader: null);

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
        Assert.Equal(JsonValueKind.Null, json.GetProperty("id").ValueKind);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"jsonrpc":"1.0","id":1,"method":"tools/list"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":123}""")]
    [InlineData("""{"jsonrpc":"2.0","id":null,"method":"tools/list"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1.5,"method":"tools/list"}""")]
    public async Task Post_InvalidEnvelope_ReturnsInvalidRequest(string body)
    {
        McpController controller = CreateController(body);

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        AssertError(json, McpErrorCodes.InvalidRequest, "Invalid Request");
    }

    [Fact]
    public async Task Post_SessionHeader_IsIgnored()
    {
        McpController controller = CreateController(
            RequestBody(),
            handlers: [new ToolsListHandler()],
            sessionId: "session-1"
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, json.GetProperty("id").GetInt32());
        Assert.True(json.TryGetProperty("result", out _));
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""")]
    [InlineData(
        """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":123,"io.modelcontextprotocol/clientCapabilities":{}}}}"""
    )]
    public async Task Post_MissingOrMalformedRequestMetadata_ReturnsInvalidParams(string body)
    {
        McpController controller = CreateController(body);

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.InvalidParams, "Invalid params");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2025-11-25")]
    public async Task Post_MissingOrMismatchedProtocolVersionHeader_ReturnsHeaderMismatch(
        string? headerValue
    )
    {
        McpController controller = CreateController(
            RequestBody(),
            protocolVersionHeader: headerValue
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Post_MissingProtocolVersionHeaderWithInvalidEnvelope_ReturnsHeaderMismatch()
    {
        McpController controller = CreateController(
            """{"jsonrpc":"1.0","id":1,"method":"tools/list"}""",
            protocolVersionHeader: null
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "tools/call")]
    public async Task Post_MissingOrMismatchedMethodHeader_ReturnsHeaderMismatch(
        bool includeMethodHeader,
        string? methodHeader
    )
    {
        McpController controller = CreateController(
            RequestBody(),
            includeMethodHeader: includeMethodHeader,
            methodHeader: methodHeader
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "other_tool")]
    [InlineData(true, "=?base64?not-valid-base64?=")]
    [InlineData(true, "=?base64? Zm9v?=")]
    [InlineData(true, " padded ")]
    public async Task Post_MissingOrMismatchedNameHeader_ReturnsHeaderMismatch(
        bool includeNameHeader,
        string? nameHeader
    )
    {
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "missing_tool"
            ),
            handlers: [new ToolsCallHandler()],
            includeNameHeader: includeNameHeader,
            nameHeader: nameHeader
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Post_NonAsciiPlainNameHeader_ReturnsHeaderMismatch()
    {
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "café"
            ),
            handlers: [new ToolsCallHandler()],
            nameHeader: "café"
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
    }

    [Fact]
    public async Task Post_InvalidUtf8Base64NameHeader_ReturnsHeaderMismatch()
    {
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "\uFFFD"
            ),
            handlers: [new ToolsCallHandler()],
            nameHeader: "=?base64?/w==?="
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.HeaderMismatch, "Header mismatch");
    }

    [Fact]
    public async Task Post_UnsupportedProtocolVersion_ReturnsUnsupportedProtocolVersionError()
    {
        const string unsupportedVersion = "2099-01-01";
        McpController controller = CreateController(
            RequestBody(protocolVersion: unsupportedVersion),
            protocolVersionHeader: unsupportedVersion
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status400BadRequest);
        AssertError(json, McpErrorCodes.UnsupportedProtocolVersion, "Unsupported protocol version");

        JsonElement data = json.GetProperty("error").GetProperty("data");
        JsonElement supported = Assert.Single(data.GetProperty("supported").EnumerateArray());
        Assert.Equal(ProtocolVersion, supported.GetString());
        Assert.Equal(unsupportedVersion, data.GetProperty("requested").GetString());
    }

    [Fact]
    public async Task Post_CancelledNotification_ReturnsAcceptedWithoutInvokingHandlers()
    {
        IMcpCommandHandler handler = A.Fake<IMcpCommandHandler>();
        McpController controller = CreateController(
            RequestBody(
                McpMethods.CancelledNotification,
                id: null,
                includeMeta: false,
                configureParams: parameters => parameters["requestId"] = 1
            ),
            handlers: [handler]
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        AssertStatusCode(result, StatusCodes.Status202Accepted);
        A.CallTo(() =>
                handler.HandleAsync(A<JsonRpcRequest>._, A<HttpContext>._, A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", ProtocolVersion)]
    [InlineData(
        """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}""",
        "2099-01-01"
    )]
    [InlineData(
        """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":true}}""",
        ProtocolVersion
    )]
    [InlineData(
        """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1.5}}""",
        ProtocolVersion
    )]
    public async Task Post_InvalidNotification_ReturnsBadRequest(string body, string headerValue)
    {
        McpController controller = CreateController(body, protocolVersionHeader: headerValue);

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        AssertStatusCode(result, StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task Post_UnregisteredMethod_ReturnsMethodNotFound()
    {
        McpController controller = CreateController(RequestBody("initialize"));

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result, StatusCodes.Status404NotFound);
        AssertError(json, McpErrorCodes.MethodNotFound, "Method not found");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Post_MatchingHandler_ReceivesValidatedRequestAndCancellationToken()
    {
        JsonElement requestId = JsonElement.Parse("1");
        JsonRpcResponse expectedResponse = new JsonRpcResultResponse(requestId, new { ok = true });
        IMcpCommandHandler otherHandler = A.Fake<IMcpCommandHandler>();
        A.CallTo(() => otherHandler.Method).Returns("tools/other");

        IMcpCommandHandler handler = A.Fake<IMcpCommandHandler>();
        A.CallTo(() => handler.Method).Returns(McpMethods.ToolsList);
        JsonRpcRequest? capturedRequest = null;
        HttpContext? capturedHttpContext = null;
        CancellationToken capturedToken = default;
        A.CallTo(() =>
                handler.HandleAsync(A<JsonRpcRequest>._, A<HttpContext>._, A<CancellationToken>._)
            )
            .ReturnsLazily(
                (JsonRpcRequest request, HttpContext httpContext, CancellationToken token) =>
                {
                    capturedRequest = request;
                    capturedHttpContext = httpContext;
                    capturedToken = token;
                    return Task.FromResult(expectedResponse);
                }
            );

        using CancellationTokenSource cancellationTokenSource = new();
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsList,
                configureParams: parameters => parameters["cursor"] = "next-page"
            ),
            handlers: [otherHandler, handler]
        );

        IResult result = (await controller.Post(cancellationTokenSource.Token)).Result;

        JsonElement json = ReadJsonResult(result);
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, json.GetProperty("id").GetInt32());
        Assert.True(json.GetProperty("result").GetProperty("ok").GetBoolean());

        Assert.NotNull(capturedRequest);
        Assert.Equal(1, capturedRequest.Id.GetInt32());
        Assert.Equal(McpMethods.ToolsList, capturedRequest.Method);
        Assert.Equal(ProtocolVersion, capturedRequest.ProtocolVersion);
        Assert.Equal("next-page", capturedRequest.Params!.Value.GetProperty("cursor").GetString());
        Assert.Equal(JsonValueKind.Object, capturedRequest.ClientCapabilities.ValueKind);
        Assert.Same(controller.HttpContext, capturedHttpContext);
        Assert.Equal(cancellationTokenSource.Token, capturedToken);

        A.CallTo(() =>
                otherHandler.HandleAsync(
                    A<JsonRpcRequest>._,
                    A<HttpContext>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
        A.CallTo(() =>
                handler.HandleAsync(A<JsonRpcRequest>._, A<HttpContext>._, A<CancellationToken>._)
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Post_ServerDiscover_ReturnsSupportedVersionsAndCapabilities()
    {
        McpController controller = CreateController(
            RequestBody(McpMethods.ServerDiscover),
            handlers: [new ServerDiscoverHandler()]
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement resultJson = ReadJsonResult(result).GetProperty("result");
        JsonElement version = Assert.Single(
            resultJson.GetProperty("supportedVersions").EnumerateArray()
        );
        Assert.Equal(ProtocolVersion, version.GetString());
        Assert.False(
            resultJson
                .GetProperty("capabilities")
                .GetProperty("tools")
                .GetProperty("listChanged")
                .GetBoolean()
        );
        Assert.Equal(0, resultJson.GetProperty("ttlMs").GetInt32());
        Assert.Equal("private", resultJson.GetProperty("cacheScope").GetString());
        Assert.Equal("complete", resultJson.GetProperty("resultType").GetString());
    }

    [Fact]
    public async Task Post_ToolsList_ReturnsEmptyToolListWithCacheMetadata()
    {
        McpController controller = CreateController(
            RequestBody(McpMethods.ToolsList),
            handlers: [new ToolsListHandler()]
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement resultJson = ReadJsonResult(result).GetProperty("result");
        Assert.Empty(resultJson.GetProperty("tools").EnumerateArray());
        Assert.Equal(0, resultJson.GetProperty("ttlMs").GetInt32());
        Assert.Equal("private", resultJson.GetProperty("cacheScope").GetString());
        Assert.Equal("complete", resultJson.GetProperty("resultType").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("123")]
    [InlineData("\"   \"")]
    public async Task Post_ToolsCall_InvalidParams_ReturnsInvalidParams(string? nameJson)
    {
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters =>
                {
                    if (nameJson is not null)
                    {
                        parameters["name"] = JsonNode.Parse(nameJson);
                    }
                }
            ),
            handlers: [new ToolsCallHandler()]
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        AssertError(json, McpErrorCodes.InvalidParams, "Invalid params");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Post_ToolsCall_UnknownTool_ReturnsInvalidParams()
    {
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "missing_tool"
            ),
            handlers: [new ToolsCallHandler()]
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        AssertError(json, McpErrorCodes.InvalidParams, "Unknown tool: missing_tool");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Post_ToolsCall_Base64EncodedNameHeader_MatchesBody()
    {
        string encodedName =
            "=?base64?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("missing_tool")) + "?=";
        McpController controller = CreateController(
            RequestBody(
                McpMethods.ToolsCall,
                configureParams: parameters => parameters["name"] = "missing_tool"
            ),
            handlers: [new ToolsCallHandler()],
            nameHeader: encodedName
        );

        IResult result = (await controller.Post(CancellationToken.None)).Result;

        JsonElement json = ReadJsonResult(result);
        AssertError(json, McpErrorCodes.InvalidParams, "Unknown tool: missing_tool");
        Assert.Equal(1, json.GetProperty("id").GetInt32());
    }

    private static McpController CreateController(
        string body,
        IMcpCommandHandler[]? handlers = null,
        string? protocolVersionHeader = ProtocolVersion,
        string? sessionId = null,
        string? methodHeader = null,
        bool includeMethodHeader = true,
        string? nameHeader = null,
        bool includeNameHeader = true
    )
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("reciplex.test");

        if (protocolVersionHeader is not null)
        {
            httpContext.Request.Headers[ProtocolVersionHeader] = protocolVersionHeader;
        }

        (string? derivedMethod, string? derivedName) = DeriveRequestHeaders(body);
        if (includeMethodHeader)
        {
            string? value = methodHeader ?? derivedMethod;
            if (value is not null)
            {
                httpContext.Request.Headers[MethodHeader] = value;
            }
        }

        if (includeNameHeader)
        {
            string? value = nameHeader ?? derivedName;
            if (!string.IsNullOrWhiteSpace(value))
            {
                httpContext.Request.Headers[NameHeader] = value;
            }
        }

        if (sessionId is not null)
        {
            httpContext.Request.Headers[SessionIdHeader] = sessionId;
        }

        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));

        return new McpController(handlers ?? [])
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static (string? Method, string? Name) DeriveRequestHeaders(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? method =
                root.TryGetProperty("method", out JsonElement methodElement)
                && methodElement.ValueKind == JsonValueKind.String
                    ? methodElement.GetString()
                    : null;

            string? name = null;
            if (
                root.TryGetProperty("params", out JsonElement parameters)
                && parameters.ValueKind == JsonValueKind.Object
            )
            {
                if (
                    parameters.TryGetProperty("name", out JsonElement nameElement)
                    && nameElement.ValueKind == JsonValueKind.String
                )
                {
                    name = nameElement.GetString();
                }
                else if (
                    parameters.TryGetProperty("uri", out JsonElement uriElement)
                    && uriElement.ValueKind == JsonValueKind.String
                )
                {
                    name = uriElement.GetString();
                }
            }

            return (method, name);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string RequestBody(
        string method = McpMethods.ToolsList,
        string protocolVersion = ProtocolVersion,
        bool includeParams = true,
        bool includeMeta = true,
        int? id = 1,
        Action<JsonObject>? configureParams = null
    )
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["method"] = method };
        if (id is { } idValue)
        {
            request["id"] = JsonValue.Create(idValue);
        }

        if (includeParams)
        {
            JsonObject parameters = new();
            if (includeMeta)
            {
                parameters["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = protocolVersion,
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                };
            }

            configureParams?.Invoke(parameters);
            request["params"] = parameters;
        }

        return request.ToJsonString();
    }

    private static JsonElement ReadJsonResult(
        IResult result,
        int expectedStatusCode = StatusCodes.Status200OK
    )
    {
        return result switch
        {
            JsonHttpResult<JsonRpcResultResponse> json => ReadJsonResult(json, expectedStatusCode),
            JsonHttpResult<JsonRpcErrorResponse> json => ReadJsonResult(json, expectedStatusCode),
            _ => throw new Xunit.Sdk.XunitException(
                $"Expected a JSON result, got {result.GetType().Name}."
            ),
        };
    }

    private static JsonElement ReadJsonResult<TValue>(
        JsonHttpResult<TValue> jsonResult,
        int expectedStatusCode
    )
    {
        Assert.Equal(expectedStatusCode, jsonResult.StatusCode ?? StatusCodes.Status200OK);
        Assert.NotNull(jsonResult.Value);
        return JsonSerializer.SerializeToElement(jsonResult.Value, JsonOptions);
    }

    private static void AssertError(JsonElement json, int code, string message)
    {
        Assert.Equal("2.0", json.GetProperty("jsonrpc").GetString());
        JsonElement error = json.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetInt32());
        Assert.Equal(message, error.GetProperty("message").GetString());
    }

    private static void AssertStatusCode(IResult result, int statusCode)
    {
        StatusCodeHttpResult statusCodeResult = Assert.IsType<StatusCodeHttpResult>(result);
        Assert.Equal(statusCode, statusCodeResult.StatusCode);
    }
}
