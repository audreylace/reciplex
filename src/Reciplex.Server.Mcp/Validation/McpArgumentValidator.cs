using System.Text.Json;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Validation;

/// <summary>
/// Shared argument validation for MCP tools.
/// </summary>
internal static class McpArgumentValidator
{
    /// <summary>
    /// Rejects any argument not present in the allowed name list.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="allowed">the allowed argument names</param>
    public static void RejectUnknownArguments(
        RequestContext<CallToolRequestParams> context,
        params string[] allowed
    )
    {
        IDictionary<string, JsonElement>? arguments = context.Params?.Arguments;
        if (arguments is null)
        {
            return;
        }

        foreach (string key in arguments.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw McpToolException.Validation($"Unknown argument '{key}'.", key);
            }
        }
    }

    /// <summary>
    /// Throws a validation tool error for the first FluentValidation failure.
    /// </summary>
    /// <param name="validationResult">the validation result to inspect</param>
    public static void ThrowFirstErrorIfInvalid(ValidationResult validationResult)
    {
        if (validationResult.IsValid)
        {
            return;
        }

        ValidationFailure failure = validationResult.Errors[0];
        throw ToValidationException(failure.PropertyName, failure.ErrorMessage);
    }

    /// <summary>
    /// Decodes a required key argument, rejecting null or blank values before decoding.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="key">the required key argument</param>
    /// <param name="field">the argument field name</param>
    /// <param name="label">the human-readable key label</param>
    /// <param name="notFoundMessage">the message when the key does not decode</param>
    /// <returns>the decoded non-negative id</returns>
    public static long DecodeRequiredKey(
        IStringIdProvider stringIdProvider,
        string? key,
        string field,
        string label,
        string notFoundMessage
    )
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw McpToolException.Validation($"{label} is required.", field);
        }

        if (stringIdProvider.AsNonNegativeLong(key) is not long id)
        {
            throw McpToolException.NotFound(notFoundMessage);
        }

        return id;
    }

    /// <summary>
    /// Converts a domain validation failure to a validation tool error.
    /// </summary>
    /// <param name="validationFailure">the domain validation failure</param>
    /// <param name="mapField">optional field name mapper</param>
    /// <returns>the validation tool exception</returns>
    public static McpToolException ToValidationException(
        ValidationFailureResult validationFailure,
        Func<string, string>? mapField = null
    )
    {
        KeyValuePair<string, string[]> error = validationFailure.Errors.First();
        string field = mapField is null ? error.Key : mapField(error.Key);
        return ToValidationException(field, error.Value[0]);
    }

    /// <summary>
    /// Creates a validation tool error with a camelCase field name.
    /// </summary>
    /// <param name="propertyName">the property name</param>
    /// <param name="message">the validation error message</param>
    /// <returns>the validation tool exception</returns>
    private static McpToolException ToValidationException(string propertyName, string message)
    {
        string field = string.Join(
            '.',
            propertyName
                .Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(JsonNamingPolicy.CamelCase.ConvertName)
        );
        return McpToolException.Validation(message, field);
    }
}
