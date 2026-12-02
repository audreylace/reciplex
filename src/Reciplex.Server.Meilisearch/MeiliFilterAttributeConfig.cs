namespace Reciplex.Server.Meilisearch;

/// <summary>
/// configuration describing an attribute
/// </summary>
public class MeiliFilterAttributeConfig
{
    /// <summary>
    /// set of patterns describing the attribute
    /// </summary>
    public required List<string> AttributePatterns { get; init; }
}
