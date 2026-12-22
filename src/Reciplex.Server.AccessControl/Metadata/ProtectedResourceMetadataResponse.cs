using System.Text.Json.Serialization;

namespace Reciplex.Server.AccessControl.Metadata;

/// <summary>
/// OAuth 2.0 protected resource metadata response
/// </summary>
public class ProtectedResourceMetadataResponse
{
    /// <summary>
    /// The protected resource identifier
    /// </summary>
    [JsonPropertyName("resource")]
    public required string Resource { get; init; }

    /// <summary>
    /// Authorization servers trusted to issue tokens for this resource
    /// </summary>
    [JsonPropertyName("authorization_servers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AuthorizationServers { get; init; }

    /// <summary>
    /// Supported bearer token presentation methods
    /// </summary>
    [JsonPropertyName("bearer_methods_supported")]
    public required IReadOnlyList<string> BearerMethodsSupported { get; init; }

    /// <summary>
    /// Scopes supported by this resource
    /// </summary>
    [JsonPropertyName("scopes_supported")]
    public required IReadOnlyList<string> ScopesSupported { get; init; }
}
