using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A recipe book accessible to the resolved account.
/// </summary>
public sealed class Book
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

    /// <summary>
    /// The book name.
    /// </summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    /// The book short description.
    /// </summary>
    [JsonPropertyName("shortDescription")]
    public required string ShortDescription { get; init; }

    /// <summary>
    /// Whether the resolved account owns the book.
    /// </summary>
    [JsonPropertyName("owned")]
    public required bool Owned { get; init; }

    /// <summary>
    /// The caller's permissions on the book.
    /// </summary>
    [JsonPropertyName("permissions")]
    public required BookPermissions Permissions { get; init; }

    /// <summary>
    /// The book sharing state.
    /// </summary>
    [JsonPropertyName("sharing")]
    public required BookSharing Sharing { get; init; }

    /// <summary>
    /// The opaque book version used for later mutations.
    /// </summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    /// <summary>
    /// When the book was created.
    /// </summary>
    [JsonPropertyName("created")]
    public required string Created { get; init; }

    /// <summary>
    /// When the book was last modified.
    /// </summary>
    [JsonPropertyName("lastModified")]
    public required string LastModified { get; init; }
}
