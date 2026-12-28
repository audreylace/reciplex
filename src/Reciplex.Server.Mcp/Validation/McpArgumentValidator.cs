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
    /// The default page size when the caller omits the limit.
    /// </summary>
    public const int DefaultLimit = 25;

    /// <summary>
    /// The minimum allowed page size.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed page size.
    /// </summary>
    private const int MaxLimit = 100;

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
    /// Validates the limit and decodes the optional cursor argument for a page request.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="limit">the requested page size</param>
    /// <param name="cursor">the optional continuation token</param>
    /// <returns>the effective page size and decoded cursor id</returns>
    public static (int Limit, long? CursorId) ParsePage(
        IStringIdProvider stringIdProvider,
        int? limit,
        string? cursor
    )
    {
        int effectiveLimit = limit ?? DefaultLimit;
        if (effectiveLimit is < MinLimit or > MaxLimit)
        {
            throw McpToolException.Validation(
                $"Limit must be between {MinLimit} and {MaxLimit}.",
                "limit"
            );
        }

        long? cursorId = null;
        if (cursor is not null)
        {
            if (string.IsNullOrWhiteSpace(cursor))
            {
                throw McpToolException.Validation("Cursor must not be empty.", "cursor");
            }

            if (stringIdProvider.AsNonNegativeLong(cursor) is not long decodedId)
            {
                throw McpToolException.Validation("Cursor is invalid.", "cursor");
            }

            cursorId = decodedId;
        }

        return (effectiveLimit, cursorId);
    }

    /// <summary>
    /// Returns whether an optional string argument was supplied and rejects explicit nulls.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="argument">the argument name</param>
    /// <param name="value">the bound argument value</param>
    /// <param name="label">the human-readable argument label</param>
    /// <returns>whether the argument was present</returns>
    public static bool HasProvidedArgument(
        RequestContext<CallToolRequestParams> context,
        string argument,
        string? value,
        string label
    )
    {
        bool hasArgument = context.Params?.Arguments?.ContainsKey(argument) == true;
        if (hasArgument && value is null)
        {
            throw McpToolException.Validation($"{label} must not be null.", argument);
        }

        return hasArgument;
    }

    /// <summary>
    /// Decodes a required book key argument.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="bookKey">the required book key argument</param>
    /// <returns>the decoded non-negative book id</returns>
    public static long DecodeRequiredBookId(IStringIdProvider stringIdProvider, string? bookKey) =>
        DecodeRequiredKey(stringIdProvider, bookKey, "bookKey", "Book key", "Book was not found.");

    /// <summary>
    /// Decodes an optional book key argument when present.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="bookKey">the optional book key argument</param>
    /// <returns>the decoded non-negative book id, or null when omitted</returns>
    public static long? DecodeOptionalBookId(IStringIdProvider stringIdProvider, string? bookKey)
    {
        if (bookKey is null)
        {
            return null;
        }

        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long id)
        {
            throw McpToolException.NotFound("Book was not found.");
        }

        return id;
    }

    /// <summary>
    /// Decodes a required collaborator key argument.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="collaboratorKey">the required collaborator key argument</param>
    /// <returns>the decoded non-negative collaborator id</returns>
    public static long DecodeRequiredCollaboratorId(
        IStringIdProvider stringIdProvider,
        string? collaboratorKey
    ) =>
        DecodeRequiredKey(
            stringIdProvider,
            collaboratorKey,
            "collaboratorKey",
            "Collaborator key",
            "Access entry was not found."
        );

    /// <summary>
    /// Decodes a required recipe key argument.
    /// </summary>
    /// <param name="stringIdProvider">the key decoder</param>
    /// <param name="recipeKey">the required recipe key argument</param>
    /// <returns>the decoded non-negative recipe id</returns>
    public static long DecodeRequiredRecipeId(
        IStringIdProvider stringIdProvider,
        string? recipeKey
    ) =>
        DecodeRequiredKey(
            stringIdProvider,
            recipeKey,
            "recipeKey",
            "Recipe key",
            "Recipe was not found."
        );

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
