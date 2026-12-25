using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The result of withdrawing a book access request.
/// </summary>
public sealed class WithdrawBookAccessResult
{
    /// <summary>
    /// The opaque book key.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

    /// <summary>
    /// Whether the access entry was withdrawn.
    /// </summary>
    [JsonPropertyName("withdrawn")]
    public required bool Withdrawn { get; init; }
}
