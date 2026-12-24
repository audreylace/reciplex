using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// A recipe accessible to the resolved account.
/// </summary>
public sealed class RecipeView
{
    /// <summary>
    /// The opaque recipe key.
    /// </summary>
    [JsonPropertyName("recipeKey")]
    public required string RecipeKey { get; init; }

    /// <summary>
    /// The opaque key of the book containing the recipe.
    /// </summary>
    [JsonPropertyName("bookKey")]
    public required string BookKey { get; init; }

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
    /// The recipe details in markdown.
    /// </summary>
    [JsonPropertyName("details")]
    public required string Details { get; init; }

    /// <summary>
    /// The caller's permissions on the recipe.
    /// </summary>
    [JsonPropertyName("permissions")]
    public required RecipePermissions Permissions { get; init; }

    /// <summary>
    /// The opaque recipe version used for later mutations.
    /// </summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    /// <summary>
    /// When the recipe was created.
    /// </summary>
    [JsonPropertyName("created")]
    public required string Created { get; init; }

    /// <summary>
    /// When the recipe was last modified.
    /// </summary>
    [JsonPropertyName("lastModified")]
    public required string LastModified { get; init; }
}
