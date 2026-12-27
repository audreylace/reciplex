namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// A recipe book accessible to the resolved account.
/// </summary>
public sealed class Book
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
    /// Whether the resolved account owns the book.
    /// </summary>
    public required bool Owned { get; init; }

    /// <summary>
    /// Whether the resolved account can edit the book.
    /// </summary>
    public required bool MayEdit { get; init; }

    /// <summary>
    /// The book sharing state.
    /// </summary>
    public required BookSharing Sharing { get; init; }

    /// <summary>
    /// The opaque book version used for later mutations.
    /// </summary>
    public required string Version { get; init; }
}
