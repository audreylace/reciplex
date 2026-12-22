using System.Text.Json.Nodes;

namespace Reciplex.Server.Mcp.Errors;

/// <summary>
/// Represents a tool failure that should be returned as an error tool result.
/// </summary>
public sealed class McpToolException(string code, string message, JsonObject? details = null)
    : Exception(message)
{
    public const string ValidationErrorCode = "validation_error";
    public const string UnknownToolCode = "unknown_tool";
    public const string InternalErrorCode = "internal_error";

    public string Code { get; } = code;

    public JsonObject? Details { get; } = details;

    /// <summary>
    /// Creates a validation error.
    /// </summary>
    /// <param name="message">the error message</param>
    /// <param name="field">the invalid field, if known</param>
    /// <returns>the tool exception</returns>
    public static McpToolException Validation(string message, string? field = null)
    {
        JsonObject details = new() { ["message"] = message };
        if (!string.IsNullOrEmpty(field))
        {
            details["field"] = field;
        }

        return new(ValidationErrorCode, message, details);
    }

    /// <summary>
    /// Creates an unknown-tool error.
    /// </summary>
    /// <param name="name">the requested tool name</param>
    /// <returns>the tool exception</returns>
    public static McpToolException UnknownTool(string name) =>
        new(UnknownToolCode, $"Unknown tool '{name}'.");

    /// <summary>
    /// Creates an internal error without exposing implementation details.
    /// </summary>
    /// <returns>the tool exception</returns>
    public static McpToolException Internal() =>
        new(InternalErrorCode, "An unexpected error occurred.");
}
