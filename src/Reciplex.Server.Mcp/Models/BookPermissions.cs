using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The caller's permissions on a recipe book.
/// </summary>
public sealed class BookPermissions
{
    /// <summary>
    /// Whether the caller can edit the book.
    /// </summary>
    [JsonPropertyName("mayEdit")]
    public required bool MayEdit { get; init; }

    /// <summary>
    /// Whether the caller can delete the book.
    /// </summary>
    [JsonPropertyName("mayDelete")]
    public required bool MayDelete { get; init; }

    /// <summary>
    /// Whether the caller can share the book.
    /// </summary>
    [JsonPropertyName("mayShare")]
    public required bool MayShare { get; init; }

    /// <summary>
    /// Whether the caller can manage access to the book.
    /// </summary>
    [JsonPropertyName("mayManageAccess")]
    public required bool MayManageAccess { get; init; }
}
