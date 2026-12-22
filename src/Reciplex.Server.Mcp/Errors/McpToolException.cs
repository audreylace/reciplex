using System.Text.Json.Nodes;

namespace Reciplex.Server.Mcp.Errors;

/// <summary>
/// Represents a tool failure that should be returned as an error tool result.
/// </summary>
/// <param name="code">the stable error code</param>
/// <param name="message">the human-readable error message</param>
/// <param name="details">optional structured error details</param>
public sealed class McpToolException(string code, string message, JsonObject? details = null)
    : Exception(message)
{
    /// <summary>
    /// The error code for validation failures.
    /// </summary>
    public const string ValidationErrorCode = "validation_error";

    /// <summary>
    /// The error code for unknown-tool failures.
    /// </summary>
    public const string UnknownToolCode = "unknown_tool";

    /// <summary>
    /// The error code for internal failures.
    /// </summary>
    public const string InternalErrorCode = "internal_error";

    /// <summary>
    /// The stable error code.
    /// </summary>
    public string Code { get; } = code;

    /// <summary>
    /// Optional structured error details.
    /// </summary>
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
