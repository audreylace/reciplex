namespace Reciplex.Server.Mcp;

/// <summary>
/// JSON-RPC and MCP error codes.
/// </summary>
public static class McpErrorCodes
{
    /// <summary>
    /// Invalid JSON was received.
    /// </summary>
    public const int ParseError = -32700;

    /// <summary>
    /// The message is not a valid JSON-RPC request object.
    /// </summary>
    public const int InvalidRequest = -32600;

    /// <summary>
    /// The requested method is unknown or not supported.
    /// </summary>
    public const int MethodNotFound = -32601;

    /// <summary>
    /// The method parameters are invalid or malformed.
    /// </summary>
    public const int InvalidParams = -32602;

    /// <summary>
    /// An unexpected server error occurred.
    /// </summary>
    public const int InternalError = -32603;

    /// <summary>
    /// HTTP headers are missing, malformed, or do not match the request body.
    /// </summary>
    public const int HeaderMismatch = -32020;

    /// <summary>
    /// The requested MCP protocol version is not supported.
    /// </summary>
    public const int UnsupportedProtocolVersion = -32022;
}
