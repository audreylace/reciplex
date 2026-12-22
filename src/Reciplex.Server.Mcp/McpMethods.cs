namespace Reciplex.Server.Mcp;

/// <summary>
/// MCP JSON-RPC method and notification names.
/// </summary>
public static class McpMethods
{
    /// <summary>
    /// The <c>server/discover</c> method.
    /// </summary>
    public const string ServerDiscover = "server/discover";

    /// <summary>
    /// The <c>tools/list</c> method.
    /// </summary>
    public const string ToolsList = "tools/list";

    /// <summary>
    /// The <c>tools/call</c> method.
    /// </summary>
    public const string ToolsCall = "tools/call";

    /// <summary>
    /// The <c>resources/read</c> method.
    /// </summary>
    public const string ResourcesRead = "resources/read";

    /// <summary>
    /// The <c>prompts/get</c> method.
    /// </summary>
    public const string PromptsGet = "prompts/get";

    /// <summary>
    /// The <c>notifications/cancelled</c> notification.
    /// </summary>
    public const string CancelledNotification = "notifications/cancelled";
}
