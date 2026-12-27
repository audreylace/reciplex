using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The sharing state of a recipe book.
/// </summary>
public sealed class BookSharing
{
    /// <summary>
    /// Whether sharing is enabled for the book.
    /// </summary>
    public required bool Enabled { get; init; }

    /// <summary>
    /// The public share URL, present only when sharing is enabled and the caller may share.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShareUrl { get; init; }
}
