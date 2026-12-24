using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// A recipe list entry accessible to the resolved account.
/// </summary>
public sealed class RecipeSummary
{
    /// <summary>
    /// The opaque recipe key.
    /// </summary>
    [JsonPropertyName("recipeKey")]
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The recipe name.
    /// </summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    /// The recipe short description.
    /// </summary>
    [JsonPropertyName("shortDescription")]
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The opaque key of the book containing the recipe.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

    /// <summary>
    /// The opaque recipe version used for later mutations.
    /// </summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }
}
