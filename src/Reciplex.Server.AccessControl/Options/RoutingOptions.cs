using System.ComponentModel.DataAnnotations;

namespace Reciplex.Server.AccessControl.Options;

/// <summary>
/// Settings for routing
/// </summary>
public class RoutingOptions
{
    /// <summary>
    /// Section path
    /// </summary>
    public const string SectionPath = "Reciplex:Routing";

    /// <summary>
    /// The domain the server is hosted on
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string Domain { get; set; } = "";

    /// <summary>
    /// Set to true to trust proxy headers
    /// </summary>
    public bool InsecureTrustProxy { get; set; }
}
