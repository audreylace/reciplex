using System.Text.Json.Serialization;

namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Set of attributes attached to the search index
/// </summary>
[JsonConverter(typeof(MeiliFilterAttributesConverter))]
public class MeiliFilterAttributes
{
    /// <summary>
    /// List of properties with all filtering enabled
    /// </summary>
    public required List<string> Properties { get; init; }

    /// <summary>
    /// Set of attributes with enhanced configuration
    /// </summary>
    public required List<MeiliFilterAttributeConfig> MeiliFilterAttributeConfigs { get; init; }
}
