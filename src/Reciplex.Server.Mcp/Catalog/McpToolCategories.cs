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
    /// The known category name for trash tools.
    /// </summary>
    public const string Trash = "trash";

    /// <summary>
    /// The known category name for discovery tools.
    /// </summary>
    public const string Discovery = "discovery";

    /// <summary>
    /// The known category name for sharing tools.
    /// </summary>
    public const string Sharing = "sharing";

    /// <summary>
    /// All known category names in canonical discovery order.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
        Array.AsReadOnly(new[] { Accounts, Books, Recipes, Trash, Discovery, Sharing });

    /// <summary>
    /// Determines whether a category name is known.
    /// </summary>
    /// <param name="category">the category name</param>
    /// <returns><c>true</c> when known; otherwise <c>false</c></returns>
    public static bool IsKnown(string category) =>
        category is Accounts or Books or Recipes or Trash or Discovery or Sharing;

    /// <summary>
    /// Returns the discovery summary for a known category.
    /// </summary>
    /// <param name="category">the known category name</param>
    /// <returns>the category summary</returns>
    public static string GetSummary(string category) =>
        category switch
        {
            Accounts => "Inspect and manage your local accounts.",
            Books => "Browse and manage recipe books and share links.",
            Recipes => "Browse and manage recipes.",
            Trash => "Browse, restore, and permanently delete trashed books and recipes.",
            Discovery => "Search accessible books and recipes.",
            Sharing => "Request and manage book access.",
            _ => throw new ArgumentOutOfRangeException(
                nameof(category),
                category,
                "Unknown MCP tool category."
            ),
        };
}
