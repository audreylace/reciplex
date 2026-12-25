using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Discovery;

/// <summary>
/// A recipe or book search result item.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RecipeSearchResultItem), "recipe")]
[JsonDerivedType(typeof(BookSearchResultItem), "book")]
public abstract class SearchResultItem { }
