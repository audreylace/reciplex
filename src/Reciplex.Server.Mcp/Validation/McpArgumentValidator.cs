using System.Text.Json;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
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
    public static void ThrowIfInvalid(ValidationResult validationResult)
    {
        if (validationResult.IsValid)
        {
            return;
        }

        ValidationFailure failure = validationResult.Errors[0];
        throw ToValidationException(failure.PropertyName, failure.ErrorMessage);
    }

    /// <summary>
    /// Converts a domain validation failure to a validation tool error.
    /// </summary>
    /// <param name="validationFailure">the domain validation failure</param>
    /// <returns>the validation tool exception</returns>
    public static McpToolException ToValidationException(ValidationFailureResult validationFailure)
    {
        KeyValuePair<string, string[]> error = validationFailure.Errors.First();
        return ToValidationException(error.Key, error.Value[0]);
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
