namespace Reciplex.Server.Host.Models;

/// <summary>
/// Model of the response from the search availability endpoint
/// </summary>
public class SearchEnabledJsonResponse
{
    /// <summary>
    /// True when the search feature is enabled
    /// </summary>
    public required bool Enabled { get; init; }
}
