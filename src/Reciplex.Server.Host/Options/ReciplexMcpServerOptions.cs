using Reciplex.Server.AccessControl.Options;

namespace Reciplex.Server.Host.Options;

/// <summary>
/// Configures the MCP server. The MCP server uses
/// the <see cref="ReciplexOpenIdConnectOptions"/> oauth server
/// to issue JWT tokens.
/// </summary>
public class ReciplexMcpServerOptions
{
    /// <summary>
    /// Set to true to enable the MCP server feature
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The MCP server audience as issued by the OIDC server configured by <see cref="ReciplexOpenIdConnectOptions"/> and
    /// <see cref="ReciplexOpenIdConnectSecretsOptions"/>.
    /// </summary>
    public string Audience { get; set; } = "";
}
