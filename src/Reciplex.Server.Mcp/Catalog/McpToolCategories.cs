namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Known workflow tool categories exposed through the MCP catalog.
/// </summary>
public static class McpToolCategories
{
    /// <summary>
    /// The known category name for account tools.
    /// </summary>
    public const string Accounts = "accounts";

    /// <summary>
    /// The known category name for book tools.
    /// </summary>
    public const string Books = "books";

    /// <summary>
    /// The known category name for recipe tools.
    /// </summary>
    public const string Recipes = "recipes";

    /// <summary>
    /// The known category name for discovery tools.
    /// </summary>
    public const string Discovery = "discovery";

    /// <summary>
    /// The known category name for sharing tools.
    /// </summary>
    public const string Sharing = "sharing";

    /// <summary>
    /// Determines whether a category name is known.
    /// </summary>
    /// <param name="category">the category name</param>
    /// <returns><c>true</c> when known; otherwise <c>false</c></returns>
    public static bool IsKnown(string category) =>
        category is Accounts or Books or Recipes or Discovery or Sharing;
}
