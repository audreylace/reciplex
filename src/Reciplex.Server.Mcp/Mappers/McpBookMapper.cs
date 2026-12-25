using System.Globalization;
using NodaTime;
using NodaTime.Text;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Mappers;

/// <summary>
/// Maps recipe book domain objects to MCP result shapes.
/// </summary>
/// <param name="stringIdProvider">maps book ids to opaque book keys</param>
/// <param name="publicUrlBuilder">builds public share URLs</param>
public sealed class McpBookMapper(
    IStringIdProvider stringIdProvider,
    McpPublicUrlBuilder publicUrlBuilder
)
{
    /// <summary>
    /// Maps a recipe book for the resolved account.
    /// </summary>
    /// <param name="book">the book domain object</param>
    /// <param name="accountUserId">the resolved account's user id</param>
    /// <returns>the MCP book result</returns>
    public Book Map(RecipeBookDao book, long accountUserId)
    {
        string bookKey = stringIdProvider.AsString(book.Id);
        bool sharingEnabled = !string.IsNullOrWhiteSpace(book.ShareKey);
        return new Book
        {
            BookKey = bookKey,
            Name = book.Name,
            ShortDescription = book.ShortDescription,
            Owned = book.OwningUserId == accountUserId,
            Permissions = new BookPermissions
            {
                MayEdit = book.MayEditBook,
                MayDelete = book.MayDeleteBook,
                MayShare = book.MayShareBook,
                MayManageAccess = book.MayManageAccess,
            },
            Sharing = new BookSharing
            {
                Enabled = sharingEnabled,
                ShareUrl =
                    sharingEnabled && book.MayShareBook
                        ? publicUrlBuilder.BuildBookInvitationUrl(bookKey, book.ShareKey)
                        : null,
            },
            Version = book.ConcurrencyTag,
            Created = FormatInstant(book.Created),
            LastModified = FormatInstant(book.LastModified),
        };
    }

    /// <summary>
    /// Formats a timestamp as an ISO 8601 UTC string.
    /// </summary>
    /// <param name="instant">the instant to format</param>
    /// <returns>the formatted timestamp</returns>
    private static string FormatInstant(Instant instant) =>
        instant.ToString(InstantPattern.General.PatternText, CultureInfo.InvariantCulture);
}
