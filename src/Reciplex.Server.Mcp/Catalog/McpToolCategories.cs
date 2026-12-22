namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Known workflow tool categories exposed through the MCP catalog.
/// </summary>
public static class McpToolCategories
{
    public const string Accounts = "accounts";
    public const string Books = "books";
    public const string Recipes = "recipes";
    public const string Discovery = "discovery";
    public const string Sharing = "sharing";

    /// <summary>
    /// Determines whether a category name is known.
    /// </summary>
    /// <param name="category">the category name</param>
    /// <returns><c>true</c> when known; otherwise <c>false</c></returns>
    public static bool IsKnown(string category) =>
        category is Accounts or Books or Recipes or Discovery or Sharing;
}
