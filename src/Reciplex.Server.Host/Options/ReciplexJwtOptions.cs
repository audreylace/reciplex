using System.ComponentModel.DataAnnotations;

namespace Reciplex.Server.Host.Options;

/// <summary>
/// JWT bearer authentication settings for the application
/// </summary>
public class ReciplexJwtOptions
{
    /// <summary>
    /// Section path
    /// </summary>
    public const string SectionPath = "Reciplex:Jwt";

    /// <summary>
    /// Default asymmetric signing algorithms accepted for bearer tokens
    /// </summary>
    internal static IReadOnlyList<string> DefaultAllowedAlgorithms { get; } =
    ["RS256", "RS384", "RS512", "PS256", "PS384", "PS512", "ES256", "ES384", "ES512"];

    /// <summary>
    /// Set to true to enable JWT bearer authentication
    /// </summary>
    public bool Enable { get; set; }

    /// <summary>
    /// The audience expected in bearer access tokens
    /// </summary>
    [Required]
    public string Audience { get; set; } = "";

    /// <summary>
    /// Allowed signing algorithms for bearer access tokens
    /// </summary>
    public string[] AllowedAlgorithms { get; set; } = [.. DefaultAllowedAlgorithms];

    /// <summary>
    /// Clock skew allowed when validating bearer token lifetimes, in seconds
    /// </summary>
    public int ClockSkewSeconds { get; set; } = 30;
}
