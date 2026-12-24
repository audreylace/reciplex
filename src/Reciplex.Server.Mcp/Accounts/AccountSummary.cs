using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// A local account belonging to the authenticated identity.
/// </summary>
public sealed class AccountSummary
{
    /// <summary>
    /// The opaque account key.
    /// </summary>
    [JsonPropertyName("accountKey")]
    public required string AccountKey { get; init; }

    /// <summary>
    /// The account display name.
    /// </summary>
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    /// <summary>
    /// The opaque account version used for later mutations.
    /// </summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }
}
