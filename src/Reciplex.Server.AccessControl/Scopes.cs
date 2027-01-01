namespace Reciplex.Server.AccessControl;

/// <summary>
/// Normalized OAuth scope names required by Reciplex.
/// </summary>
public static class Scopes
{
    /// <summary>
    /// Claim type carrying granted scopes
    /// </summary>
    public const string ClaimType = "scope";

    /// <summary>
    /// Access the website and HTTP API
    /// </summary>
    public const string Api = "api";

    /// <summary>
    /// Access the MCP endpoint
    /// </summary>
    public const string Mcp = "mcp";

    /// <summary>
    /// Read books, recipes, recipe lists, and search results
    /// </summary>
    public const string BooksRead = "books:read";

    /// <summary>
    /// Mutate books/recipes and manage book sharing
    /// </summary>
    public const string BooksWrite = "books:write";

    /// <summary>
    /// Manage book access entries
    /// </summary>
    public const string BookAccessManage = "book-access:manage";

    /// <summary>
    /// List/read trashed books and recipes
    /// </summary>
    public const string TrashRead = "trash:read";

    /// <summary>
    /// Restore trashed books and recipes
    /// </summary>
    public const string TrashRestore = "trash:restore";

    /// <summary>
    /// Permanently delete trashed books and recipes
    /// </summary>
    public const string TrashPurge = "trash:purge";

    /// <summary>
    /// Read the user's own book access request status
    /// </summary>
    public const string ShareRequestsRead = "share-requests:read";

    /// <summary>
    /// Request or withdraw the user's own book access
    /// </summary>
    public const string ShareRequestsWrite = "share-requests:write";

    /// <summary>
    /// List/read local accounts belonging to the authenticated subject
    /// </summary>
    public const string UsersRead = "users:read";

    /// <summary>
    /// Create/update/delete local accounts belonging to the authenticated subject
    /// </summary>
    public const string UsersWrite = "users:write";

    /// <summary>
    /// Scopes granted to the browser cookie session
    /// </summary>
    public static IReadOnlyList<string> BrowserSession { get; } =
    [
        Api,
        BooksRead,
        BooksWrite,
        BookAccessManage,
        TrashRead,
        TrashRestore,
        TrashPurge,
        ShareRequestsRead,
        ShareRequestsWrite,
        UsersRead,
        UsersWrite,
    ];

    /// <summary>
    /// All scopes supported by the Reciplex resource
    /// </summary>
    public static IReadOnlyList<string> Supported { get; } =
    [
        Api,
        Mcp,
        BooksRead,
        BooksWrite,
        BookAccessManage,
        TrashRead,
        TrashRestore,
        TrashPurge,
        ShareRequestsRead,
        ShareRequestsWrite,
        UsersRead,
        UsersWrite,
    ];
}
