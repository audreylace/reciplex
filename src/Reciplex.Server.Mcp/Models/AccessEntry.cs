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
    public required string CollaboratorKey { get; init; }

    /// <summary>
    /// The collaborator display name.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// The derived access status: pending, approved, or denied.
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Whether the collaborator may edit the book; present only when approved.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MayEdit { get; init; }
}
