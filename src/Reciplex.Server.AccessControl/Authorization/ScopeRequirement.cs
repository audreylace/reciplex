using Microsoft.AspNetCore.Authorization;

namespace Reciplex.Server.AccessControl.Authorization;

/// <summary>
/// Requires the caller to have been granted a specific normalized OAuth scope.
/// </summary>
/// <param name="scope">the required scope</param>
public sealed class ScopeRequirement(string scope) : IAuthorizationRequirement
{
    /// <summary>
    /// The required scope.
    /// </summary>
    public string Scope { get; } = scope;
}
