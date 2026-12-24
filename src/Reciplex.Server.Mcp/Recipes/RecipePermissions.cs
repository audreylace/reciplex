using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Recipes;

/// <summary>
/// The caller's permissions on a recipe.
/// </summary>
public sealed class RecipePermissions
{
    /// <summary>
    /// Whether the caller can view the recipe.
    /// </summary>
    [JsonPropertyName("mayView")]
    public required bool MayView { get; init; }

    /// <summary>
    /// Whether the caller can edit or delete the recipe.
    /// </summary>
    [JsonPropertyName("mayEdit")]
    public required bool MayEdit { get; init; }
}
