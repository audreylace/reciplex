namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Supplies the catalog category for a workflow tool.
/// </summary>
[AttributeUsage(
    AttributeTargets.Method | AttributeTargets.Class,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class McpToolCategoryAttribute : Attribute
{
    /// <summary>
    /// One of the categories in <see cref="McpToolCategories" />.
    /// </summary>
    public string Category { get; set; } = string.Empty;
}
