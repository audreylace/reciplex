namespace Reciplex.Server.Database.RecipeBooksDomain;

/// <summary>
/// Permission object for additional users who don't own the book
/// but have access.
/// </summary>
public class RecipeBookUserPermissionsDao
{
    /// <summary>
    /// Access entry primary key.
    /// </summary>
    public long Id { get; init; }

    /// <summary>
    /// User key
    /// </summary>
    public required long UserId { get; init; }

    /// <summary>
    /// Books primary key.
    /// </summary>
    public required long BookId { get; init; }

    /// <summary>
    /// When the access entry was created in UTC unix seconds.
    /// </summary>
    public long Created { get; init; }

    /// <summary>
    /// The access entry concurrency tag.
    /// </summary>
    public string ConcurrencyTag { get; init; } = "";

    /// <summary>
    /// User has access to the book. If false
    /// then all other permissions are ignored.
    /// </summary>
    public required bool MayViewBook { get; init; }

    /// <summary>
    /// User can edit book information
    /// </summary>
    public required bool MayEditBook { get; init; }

    /// <summary>
    /// If the owner has reviewed this entry yet.
    /// </summary>
    public required bool Reviewed { get; init; }

    /// <summary>
    /// the display name of the user
    /// </summary>
    public required string UserDisplayName { get; init; }
}
