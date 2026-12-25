using System.ComponentModel.DataAnnotations;

namespace Reciplex.Server.AccessControl.Options;

/// <summary>
/// Open ID Connect settings for the application
/// </summary>
public class ReciplexOpenIdConnectOptions
{
    /// <summary>
    /// Section path
    /// </summary>
    public const string SectionPath = "Reciplex:Oidc";

    /// <summary>
    /// Set to true to enable OIDC authentication
    /// </summary>
    public bool Enable { get; set; }

    /// <summary>
    /// The OIDC authority. Must be an absolute HTTP or HTTPS URI without userinfo, query, or fragment.
    /// </summary>
    [Required]
    public string Authority { get; set; } = "";

    /// <summary>
    /// The Reciplex API resource identifier. Used as the OIDC resource parameter for browser sign-in and as the expected audience for JWT bearer tokens.
    /// </summary>
    [Required]
    public string Audience { get; set; } = "";

    /// <summary>
    /// Disables HTTPs for communication with the OIDC server. Required for an HTTP <see cref="Authority"/> and for an HTTP <see cref="BackChannelHostOverride"/> when <see cref="Authority"/> is HTTPS.
    /// </summary>
    public bool InsecureDisableHttps { get; set; }

    /// <summary>
    /// Accepts any HTTPs certificate bypassing certificate chain validation
    /// </summary>
    public bool InsecureAcceptAnyServerCertificate { get; set; }

    /// <summary>
    /// Maps same-origin requests for <see cref="Authority"/> to this server origin. Must be an absolute HTTP or HTTPS origin without userinfo, query, fragment, or path.
    /// </summary>
    public string BackChannelHostOverride { get; set; } = "";
}
