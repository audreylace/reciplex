using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Reciplex.Server.Mcp.Filters;
using Reciplex.Server.Mcp.Handlers;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Controllers;

/// <summary>
/// Accepts stateless JSON-RPC requests for the 2026 revision of MCP.
/// </summary>
/// <remarks>
/// Creates the controller.
/// </remarks>
/// <param name="commandHandlers">the registered MCP command handlers</param>
[ApiController]
[Route("mcp")]
[Authorize]
[McpExceptionFilter]
[McpOriginFilter]
[McpJsonContentTypeFilter]
[McpAcceptHeaderFilter]
public class McpController(IEnumerable<IMcpCommandHandler> commandHandlers) : ControllerBase
{
    /// <summary>
    /// Handles a JSON-RPC request using the MCP 2026 Streamable HTTP request-response behavior,
    /// validating transport headers and per-request MCP metadata before dispatching to a command handler.
    /// </summary>
    /// <param name="cancellationToken">token that cancels when the client closes the connection</param>
    /// <returns>the JSON-RPC response</returns>
    [HttpPost]
    public async Task<
        Results<
            JsonHttpResult<JsonRpcResultResponse>,
            JsonHttpResult<JsonRpcErrorResponse>,
            StatusCodeHttpResult
        >
    > Post(CancellationToken cancellationToken)
    {
        JsonDocument requestDocument;
        try
        {
            requestDocument = await JsonDocument.ParseAsync(
                Request.Body,
                cancellationToken: cancellationToken
            );
        }
        catch (JsonException)
        {
            if (!TryGetProtocolVersionHeader(out _))
            {
                return HeaderMismatch(null);
            }

            return JsonRpcError(null, McpErrorCodes.ParseError, "Parse error");
        }

        using (requestDocument)
        {
            JsonElement root = requestDocument.RootElement;
            JsonElement? id = GetId(root);
            HttpContext.Items[McpExceptionFilter.RequestIdItemKey] = id;

            if (!TryGetProtocolVersionHeader(out string headerVersion))
            {
                return HeaderMismatch(id);
            }

            JsonRpcEnvelope? envelope;
            try
            {
                envelope = root.Deserialize<JsonRpcEnvelope>();
            }
            catch (JsonException)
            {
                return JsonRpcError(id, McpErrorCodes.InvalidRequest, "Invalid Request");
            }

            if (envelope is null || envelope.JsonRpc != "2.0" || envelope.Method is null)
            {
                return JsonRpcError(id, McpErrorCodes.InvalidRequest, "Invalid Request");
            }

            string methodName = envelope.Method;

            if (envelope.Id.ValueKind == JsonValueKind.Undefined)
            {
                return HandleNotification(methodName, envelope.Params, headerVersion);
            }

            if (id is null)
            {
                return JsonRpcError(null, McpErrorCodes.InvalidRequest, "Invalid Request");
            }

            if (
                !TryGetRequestMetadata(
                    envelope.Params,
                    out string protocolVersion,
                    out JsonElement clientCapabilities
                )
            )
            {
                return JsonRpcError(
                    id,
                    McpErrorCodes.InvalidParams,
                    "Invalid params",
                    httpStatusCode: StatusCodes.Status400BadRequest
                );
            }

            if (!string.Equals(headerVersion, protocolVersion, StringComparison.Ordinal))
            {
                return HeaderMismatch(id);
            }

            if (!McpProtocol.IsSupported(protocolVersion))
            {
                return JsonRpcError(
                    id,
                    McpErrorCodes.UnsupportedProtocolVersion,
                    "Unsupported protocol version",
                    new UnsupportedProtocolVersionData([McpProtocol.Version], protocolVersion),
                    StatusCodes.Status400BadRequest
                );
            }

            if (
                !HasValidMethodHeader(methodName)
                || !HasValidNameHeader(methodName, envelope.Params)
            )
            {
                return HeaderMismatch(id);
            }

            JsonElement? parameters =
                envelope.Params.ValueKind == JsonValueKind.Undefined ? null : envelope.Params;
            JsonRpcRequest request = new(
                id.Value,
                methodName,
                parameters,
                protocolVersion,
                clientCapabilities
            );

            IMcpCommandHandler? handler = commandHandlers.FirstOrDefault(candidate =>
                string.Equals(candidate.Method, methodName, StringComparison.Ordinal)
            );
            if (handler is null)
            {
                return JsonRpcError(
                    id,
                    McpErrorCodes.MethodNotFound,
                    "Method not found",
                    httpStatusCode: StatusCodes.Status404NotFound
                );
            }

            JsonRpcResponse response = await handler.HandleAsync(
                request,
                HttpContext,
                cancellationToken
            );
            return response switch
            {
                JsonRpcResultResponse resultResponse => TypedResults.Json(resultResponse),
                JsonRpcErrorResponse errorResponse => TypedResults.Json(errorResponse),
                _ => throw new InvalidOperationException("Unsupported JSON-RPC response type."),
            };
        }
    }

    /// <summary>
    /// Handles a JSON-RPC notification according to MCP Streamable HTTP notification rules.
    /// Accepted notifications return HTTP 202; rejected notifications return HTTP 400.
    /// </summary>
    /// <param name="methodName">the JSON-RPC notification method name</param>
    /// <param name="parameters">the raw JSON-RPC notification parameters, or undefined when omitted</param>
    /// <param name="headerVersion">the validated <c>MCP-Protocol-Version</c> header value</param>
    /// <returns>the HTTP status result for the notification</returns>
    private static StatusCodeHttpResult HandleNotification(
        string methodName,
        JsonElement parameters,
        string headerVersion
    )
    {
        if (
            !string.Equals(methodName, McpMethods.CancelledNotification, StringComparison.Ordinal)
            || !McpProtocol.IsSupported(headerVersion)
            || !IsValidCancelledNotification(parameters)
        )
        {
            return TypedResults.StatusCode(StatusCodes.Status400BadRequest);
        }

        return TypedResults.StatusCode(StatusCodes.Status202Accepted);
    }

    /// <summary>
    /// Validates that the required MCP <c>Mcp-Method</c> header mirrors the JSON-RPC method.
    /// </summary>
    /// <param name="methodName">the method name from the JSON-RPC request body</param>
    /// <returns><c>true</c> when the header is present and matches the method; otherwise <c>false</c></returns>
    private bool HasValidMethodHeader(string methodName)
    {
        const string methodHeaderName = "Mcp-Method";
        return Request.TryGetSingleRequestHeader(methodHeaderName, out string headerMethod)
            && IsValidPlainHeaderValue(headerMethod)
            && string.Equals(headerMethod, methodName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Validates the required MCP <c>Mcp-Name</c> header for methods whose parameters carry a
    /// name or URI, comparing it with the request body after decoding MCP header encoding.
    /// </summary>
    /// <param name="methodName">the method name from the JSON-RPC request body</param>
    /// <param name="parameters">the raw JSON-RPC request parameters</param>
    /// <returns><c>true</c> when the header is valid or not required for the method; otherwise <c>false</c></returns>
    private bool HasValidNameHeader(string methodName, JsonElement parameters)
    {
        const string nameHeaderName = "Mcp-Name";
        string? parameterName = methodName switch
        {
            McpMethods.ToolsCall or McpMethods.PromptsGet => "name",
            McpMethods.ResourcesRead => "uri",
            _ => null,
        };
        if (
            parameterName is null
            || parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty(parameterName, out JsonElement value)
            || value.ValueKind != JsonValueKind.String
        )
        {
            return true;
        }

        string expectedName = value.GetString()!;
        if (string.IsNullOrWhiteSpace(expectedName))
        {
            return true;
        }

        return Request.TryGetSingleRequestHeader(nameHeaderName, out string headerName)
            && TryDecodeHeaderValue(headerName, out string decodedName)
            && string.Equals(decodedName, expectedName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Decodes an MCP header value using the specification's <c>=?base64?...?=</c>
    /// sentinel format when present; otherwise returns the original value.
    /// </summary>
    /// <param name="headerValue">the raw HTTP header value</param>
    /// <param name="decodedValue">the decoded header value, or an empty string when decoding fails</param>
    /// <returns><c>true</c> when the value was decoded or requires no decoding; otherwise <c>false</c></returns>
    private static bool TryDecodeHeaderValue(string headerValue, out string decodedValue)
    {
        const string base64HeaderPrefix = "=?base64?";
        const string base64HeaderSuffix = "?=";
        if (
            headerValue.StartsWith(base64HeaderPrefix, StringComparison.Ordinal)
            && headerValue.EndsWith(base64HeaderSuffix, StringComparison.Ordinal)
        )
        {
            string encodedValue = headerValue[
                base64HeaderPrefix.Length..^base64HeaderSuffix.Length
            ];
            if (!encodedValue.All(IsBase64Character))
            {
                decodedValue = "";
                return false;
            }

            try
            {
                byte[] bytes = Convert.FromBase64String(encodedValue);
                decodedValue = new UTF8Encoding(false, true).GetString(bytes);
                return true;
            }
            catch (Exception exception)
                when (exception is FormatException or DecoderFallbackException)
            {
                decodedValue = "";
                return false;
            }
        }

        if (!IsValidPlainHeaderValue(headerValue))
        {
            decodedValue = "";
            return false;
        }

        decodedValue = headerValue;
        return true;
    }

    /// <summary>
    /// Determines whether a character is part of the standard Base64 alphabet.
    /// </summary>
    /// <param name="value">the character to check</param>
    /// <returns><c>true</c> when the character is a Base64 character; otherwise <c>false</c></returns>
    private static bool IsBase64Character(char value) =>
        char.IsAsciiLetterOrDigit(value) || value is '+' or '/' or '=';

    /// <summary>
    /// Determines whether a plain header value is safe ASCII without leading or trailing whitespace.
    /// </summary>
    /// <param name="value">the header value to validate</param>
    /// <returns><c>true</c> when the value can be sent unencoded; otherwise <c>false</c></returns>
    private static bool IsValidPlainHeaderValue(string value)
    {
        if (value.Length == 0 || value[0] is ' ' or '\t' || value[^1] is ' ' or '\t')
        {
            return false;
        }

        return value.All(character =>
            character is '\t' or ' ' || character is >= (char)0x21 and <= (char)0x7E
        );
    }

    /// <summary>
    /// Reads the required MCP <c>MCP-Protocol-Version</c> header as a single non-empty value.
    /// </summary>
    /// <param name="protocolVersion">the header value when valid, or an empty string otherwise</param>
    /// <returns><c>true</c> when the header is valid; otherwise <c>false</c></returns>
    private bool TryGetProtocolVersionHeader(out string protocolVersion)
    {
        const string protocolVersionHeaderName = "MCP-Protocol-Version";
        return Request.TryGetSingleRequestHeader(protocolVersionHeaderName, out protocolVersion)
            && IsValidPlainHeaderValue(protocolVersion);
    }

    /// <summary>
    /// Validates the JSON-RPC parameters of an MCP <c>notifications/cancelled</c> notification.
    /// </summary>
    /// <param name="parameters">the raw JSON-RPC notification parameters</param>
    /// <returns><c>true</c> when the cancellation parameters are valid; otherwise <c>false</c></returns>
    private static bool IsValidCancelledNotification(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            CancelledNotificationParams? notification =
                parameters.Deserialize<CancelledNotificationParams>();

            return notification is not null
                && IsValidRequestId(notification.RequestId)
                && (
                    notification.Reason.ValueKind == JsonValueKind.Undefined
                    || notification.Reason.ValueKind == JsonValueKind.String
                );
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Creates the MCP <c>HeaderMismatch</c> JSON-RPC error response with HTTP 400.
    /// </summary>
    /// <param name="id">the JSON-RPC request id, if one could be determined</param>
    /// <returns>the JSON HTTP result containing the error response</returns>
    private static JsonHttpResult<JsonRpcErrorResponse> HeaderMismatch(JsonElement? id)
    {
        return JsonRpcError(
            id,
            McpErrorCodes.HeaderMismatch,
            "Header mismatch",
            httpStatusCode: StatusCodes.Status400BadRequest
        );
    }

    /// <summary>
    /// Creates a JSON-RPC error response, optionally carrying MCP error data and a specific HTTP status.
    /// </summary>
    /// <param name="id">the JSON-RPC request id, if one could be determined</param>
    /// <param name="code">the JSON-RPC or MCP error code</param>
    /// <param name="message">the error message</param>
    /// <param name="data">optional error data, such as supported MCP protocol versions</param>
    /// <param name="httpStatusCode">the HTTP status code to return</param>
    /// <returns>the JSON HTTP result containing the error response</returns>
    private static JsonHttpResult<JsonRpcErrorResponse> JsonRpcError(
        JsonElement? id,
        int code,
        string message,
        object? data = null,
        int httpStatusCode = StatusCodes.Status200OK
    )
    {
        return TypedResults.Json(
            new JsonRpcErrorResponse(id, code, message, data),
            statusCode: httpStatusCode
        );
    }

    /// <summary>
    /// Extracts the required per-request MCP protocol version and client capabilities from
    /// <c>params._meta</c>.
    /// </summary>
    /// <param name="parameters">the raw JSON-RPC request parameters</param>
    /// <param name="protocolVersion">the MCP protocol version requested by the client</param>
    /// <param name="clientCapabilities">the client capabilities supplied for this request</param>
    /// <returns><c>true</c> when the required MCP metadata is present and valid; otherwise <c>false</c></returns>
    private static bool TryGetRequestMetadata(
        JsonElement parameters,
        out string protocolVersion,
        out JsonElement clientCapabilities
    )
    {
        protocolVersion = "";
        clientCapabilities = default;

        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            RequestParamsMetadata? metadata = parameters.Deserialize<RequestParamsMetadata>();
            RequestMetadata? meta = metadata?.Meta;
            if (
                meta is null
                || string.IsNullOrWhiteSpace(meta.ProtocolVersion)
                || meta.ClientCapabilities.ValueKind != JsonValueKind.Object
            )
            {
                return false;
            }

            protocolVersion = meta.ProtocolVersion;
            clientCapabilities = meta.ClientCapabilities;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets the JSON-RPC request id when it is a valid string or integer id, for echoing in responses.
    /// </summary>
    /// <param name="root">the parsed JSON-RPC request body</param>
    /// <returns>a cloned request id when valid; otherwise <c>null</c></returns>
    private static JsonElement? GetId(JsonElement root)
    {
        if (
            root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("id", out JsonElement id)
            && IsValidRequestId(id)
        )
        {
            return id.Clone();
        }

        return null;
    }

    /// <summary>
    /// Determines whether a JSON element is a valid JSON-RPC request id.
    /// </summary>
    /// <param name="id">the JSON element to validate</param>
    /// <returns><c>true</c> when the element is a string or integer number; otherwise <c>false</c></returns>
    private static bool IsValidRequestId(JsonElement id) =>
        id.ValueKind == JsonValueKind.String
        || (
            id.ValueKind == JsonValueKind.Number
            && id.TryGetDecimal(out decimal numericId)
            && decimal.Truncate(numericId) == numericId
        );
}
