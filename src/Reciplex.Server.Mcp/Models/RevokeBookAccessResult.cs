using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The result of revoking a book access entry.
/// </summary>
public sealed class RevokeBookAccessResult
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

    /// <summary>
    /// The opaque collaborator account key.
    /// </summary>
    [JsonPropertyName("collaboratorKey")]
    public required string CollaboratorKey { get; init; }

    /// <summary>
    /// The revoked status.
    /// </summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }
}
