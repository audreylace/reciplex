using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The caller's access status for a recipe book.
/// </summary>
public sealed class AccessStatusView
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    public required string BookKey { get; init; }

    /// <summary>
    /// The book name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The book short description.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The access status: no_request, pending, or approved.
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Whether the caller may edit the book; present only when approved.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MayEdit { get; init; }
}
