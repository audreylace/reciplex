namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A local account belonging to the authenticated identity.
/// </summary>
public sealed class AccountSummary
{
    /// <summary>
    /// The opaque account key.
    /// </summary>
    public required string AccountKey { get; init; }

    /// <summary>
    /// The account display name.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// The opaque account version used for later mutations.
    /// </summary>
    public required string Version { get; init; }
}
