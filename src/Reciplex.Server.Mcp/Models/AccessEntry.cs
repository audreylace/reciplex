using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A book access entry for a collaborator.
/// </summary>
public sealed class AccessEntry
{
    /// <summary>
    /// The opaque collaborator account key.
    /// </summary>
    [JsonPropertyName("collaboratorKey")]
    public required string CollaboratorKey { get; init; }

    /// <summary>
    /// The collaborator display name.
    /// </summary>
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    /// <summary>
    /// The derived access status: pending, approved, or denied.
    /// </summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>
    /// Whether the collaborator may edit the book; meaningful only when approved.
    /// </summary>
    [JsonPropertyName("mayEdit")]
    public required bool MayEdit { get; init; }
}
