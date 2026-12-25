using System.Globalization;
using NodaTime;
using NodaTime.Text;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Mappers;

/// <summary>
/// Maps recipe domain objects to MCP result shapes.
/// </summary>
/// <param name="stringIdProvider">maps recipe and book ids to opaque keys</param>
public sealed class McpRecipeMapper(IStringIdProvider stringIdProvider)
{
    /// <summary>
    /// Maps a recipe for the resolved account.
    /// </summary>
    /// <param name="recipe">the recipe domain object</param>
    /// <returns>the MCP recipe result</returns>
    public RecipeView Map(RecipeDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.BookId),
            Name = recipe.Name,
            ShortDescription = recipe.ShortDescription,
            Details = recipe.Details,
            Permissions = new RecipePermissions { MayView = true, MayEdit = recipe.MayEdit },
            Version = recipe.ConcurrencyTag,
            Created = FormatInstant(recipe.Created),
            LastModified = FormatInstant(recipe.LastModified),
        };

    /// <summary>
    /// Maps a recipe list entry for the resolved account.
    /// </summary>
    /// <param name="recipe">the recipe list entry</param>
    /// <returns>the MCP recipe summary</returns>
    public RecipeSummary MapSummary(RecipeListEntryDao recipe) =>
        new()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Id),
            Name = recipe.Name,
            ShortDescription = recipe.ShortDescription,
            BookKey = stringIdProvider.AsString(recipe.BookId),
            Version = recipe.ConcurrencyTag,
        };

    /// <summary>
    /// Formats a timestamp as an ISO 8601 UTC string.
    /// </summary>
    /// <param name="instant">the instant to format</param>
    /// <returns>the formatted timestamp</returns>
    private static string FormatInstant(Instant instant) =>
        instant.ToString(InstantPattern.General.PatternText, CultureInfo.InvariantCulture);
}
