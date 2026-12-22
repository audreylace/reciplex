namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Supplies the catalog category and compact summary for a workflow tool.
/// </summary>
[AttributeUsage(
    AttributeTargets.Method | AttributeTargets.Class,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpToolMetadataAttribute : Attribute
{
    /// <summary>
    /// One of the categories in <see cref="McpToolCategories" />.
    /// </summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>
    /// A one-line summary used by gateway discovery.
    /// </summary>
    public string Summary { get; set; } = string.Empty;
}
