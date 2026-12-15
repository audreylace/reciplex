namespace Reciplex.Server.Host.AccessControl;

/// <summary>
/// Result of checking a request's authentication, scopes, and account access.
/// </summary>
internal enum RequestAccessResult
{
    /// <summary>
    /// The request is authenticated, has all required scopes, and may access the target.
    /// </summary>
    Allowed,

    /// <summary>
    /// The authenticated request is missing one or more required scopes.
    /// </summary>
    MissingScope,

    /// <summary>
    /// The request is not authenticated or cannot access the target account.
    /// </summary>
    Denied,
}
