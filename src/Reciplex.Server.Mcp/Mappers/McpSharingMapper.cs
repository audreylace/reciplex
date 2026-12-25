using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Mappers;

/// <summary>
/// Maps sharing domain objects to MCP result shapes.
/// </summary>
/// <param name="stringIdProvider">maps ids to opaque keys</param>
public sealed class McpSharingMapper(IStringIdProvider stringIdProvider)
{
    /// <summary>
    /// Maps a book access request status to the MCP status view.
    /// </summary>
    /// <param name="status">the domain status</param>
    /// <returns>the MCP status view</returns>
    public AccessStatusView MapAccessStatus(RecipeBookAccessRequestStatus status)
    {
        bool isApproved = status.Status == RequestAccessToRecipeBookStatus.Approved;
        return new AccessStatusView
        {
            BookKey = stringIdProvider.AsString(status.BookId),
            Name = status.Name,
            ShortDescription = status.ShortDescription,
            Status = status.Status switch
            {
                RequestAccessToRecipeBookStatus.NoRequestInProgress => "no_request",
                RequestAccessToRecipeBookStatus.Pending => "pending",
                RequestAccessToRecipeBookStatus.Approved => "approved",
                _ => throw new InvalidOperationException("Unexpected access request status."),
            },
            MayEdit = isApproved ? status.MayEditBook : null,
        };
    }

    /// <summary>
    /// Maps a book access entry to the MCP entry shape.
    /// </summary>
    /// <param name="entry">the access entry</param>
    /// <returns>the MCP access entry</returns>
    public AccessEntry MapAccessEntry(RecipeBookUserPermissionsDao entry) =>
        new()
        {
            CollaboratorKey = stringIdProvider.AsString(entry.UserId),
            DisplayName = entry.UserDisplayName,
            Status = MapEntryStatus(entry),
            MayEdit = entry.Reviewed && entry.MayViewBook && entry.MayEditBook,
        };

    /// <summary>
    /// Derives the access entry status from its review and view permissions.
    /// </summary>
    /// <param name="entry">the access entry</param>
    /// <returns>pending, approved, or denied</returns>
    public static string MapEntryStatus(RecipeBookUserPermissionsDao entry) =>
        entry.Reviewed ? (entry.MayViewBook ? "approved" : "denied") : "pending";
}
