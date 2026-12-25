using Microsoft.AspNetCore.Authorization;

namespace Reciplex.Server.Mcp.Authorization;

/// <summary>
/// Declares the OAuth scopes a tool accepts. Multiple scopes are all required.
/// </summary>
/// <param name="scopes">the scopes required to see and invoke the tool</param>
[AttributeUsage(
    AttributeTargets.Method | AttributeTargets.Class,
    AllowMultiple = true,
    Inherited = true
)]
public sealed class RequireMcpScopeAttribute(params string[] scopes)
    : Attribute,
        IAuthorizationRequirementData
{
    /// <summary>
    /// The scopes required by this attribute.
    /// </summary>
    public IReadOnlyList<string> Scopes { get; } = ValidateScopes(scopes);

    /// <inheritdoc />
    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
        Scopes.Select(static scope => new McpScopeRequirement(scope));

    /// <summary>
    /// Validates and normalizes the scope names supplied to the attribute.
    /// </summary>
    /// <param name="scopes">the scopes supplied to the attribute</param>
    /// <returns>the distinct, non-empty scopes</returns>
    private static string[] ValidateScopes(string[] scopes)
    {
        if (scopes.Length == 0 || scopes.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException(
                "At least one non-empty scope is required.",
                nameof(scopes)
            );
        }

        return [.. scopes.Distinct(StringComparer.Ordinal)];
    }
}
