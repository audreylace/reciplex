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
    /// The error code for missing or inaccessible resources.
    /// </summary>
    public const string NotFoundCode = "not_found";

    /// <summary>
    /// The error code for sessions lacking book permission.
    /// </summary>
    public const string ForbiddenCode = "forbidden";

    /// <summary>
    /// The error code for stale versions.
    /// </summary>
    public const string VersionConflictCode = "version_conflict";

    /// <summary>
    /// The error code when account resolution requires an account.
    /// </summary>
    public const string AccountRequiredCode = "account_required";

    /// <summary>
    /// The error code when multiple accounts need explicit selection.
    /// </summary>
    public const string AccountAmbiguousCode = "account_ambiguous";

    /// <summary>
    /// The error code when search is disabled.
    /// </summary>
    public const string SearchUnavailableCode = "search_unavailable";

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
    /// Creates a missing or inaccessible resource error.
    /// </summary>
    /// <param name="message">the error message</param>
    /// <returns>the tool exception</returns>
    public static McpToolException NotFound(string message) => new(NotFoundCode, message);

    /// <summary>
    /// Creates an insufficient-permission error.
    /// </summary>
    /// <param name="message">the error message</param>
    /// <returns>the tool exception</returns>
    public static McpToolException Forbidden(string message) => new(ForbiddenCode, message);

    /// <summary>
    /// Creates a stale-version error, including the current version when readable.
    /// </summary>
    /// <param name="resource">the resource kind</param>
    /// <param name="key">the resource key</param>
    /// <param name="currentVersion">the current version when the caller can read it</param>
    /// <returns>the tool exception</returns>
    public static McpToolException VersionConflict(
        string resource,
        string key,
        string? currentVersion
    )
    {
        JsonObject details = new() { ["resource"] = resource, ["key"] = key };
        if (currentVersion is not null)
        {
            details["currentVersion"] = currentVersion;
        }

        return new(
            VersionConflictCode,
            "The resource was modified; refresh it and retry with the current version.",
            details
        );
    }

    /// <summary>
    /// Creates an account-required error.
    /// </summary>
    /// <returns>the tool exception</returns>
    public static McpToolException AccountRequired() =>
        new(
            AccountRequiredCode,
            "An account is required; create an account or specify an account key.",
            new JsonObject { ["suggestedTool"] = "create_account" }
        );

    /// <summary>
    /// Creates an ambiguous-account error listing the caller's accounts.
    /// </summary>
    /// <param name="accounts">the caller's account summaries</param>
    /// <returns>the tool exception</returns>
    public static McpToolException AccountAmbiguous(
        IEnumerable<(string AccountKey, string DisplayName)> accounts
    )
    {
        JsonArray accountArray = [];
        foreach ((string accountKey, string displayName) in accounts)
        {
            accountArray.Add(
                new JsonObject { ["accountKey"] = accountKey, ["displayName"] = displayName }
            );
        }

        return new(
            AccountAmbiguousCode,
            "Multiple accounts are available; specify an account key.",
            new JsonObject { ["accounts"] = accountArray }
        );
    }

    /// <summary>
    /// Creates a search-unavailable error suggesting the list tools.
    /// </summary>
    /// <returns>the tool exception</returns>
    public static McpToolException SearchUnavailable() =>
        new(
            SearchUnavailableCode,
            "Search is unavailable; use list_recipes or list_books instead.",
            new JsonObject { ["suggestedTools"] = new JsonArray("list_recipes", "list_books") }
        );

    /// <summary>
    /// Creates an internal error without exposing implementation details.
    /// </summary>
    /// <returns>the tool exception</returns>
    public static McpToolException Internal() =>
        new(InternalErrorCode, "An unexpected error occurred.");
}
