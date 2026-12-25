using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Reciplex.Server.AccessControl.Authorization;

/// <summary>
/// Static extension methods on <see cref="ClaimsPrincipal"/> for working with
/// OpenID Connect identities.
/// </summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Gets the principal's OIDC credentials or null if there are none
    /// </summary>
    /// <param name="principal">the authenticated principal</param>
    /// <returns>the user's authority and subject or null if the principal does not have them</returns>
    public static (string Authority, string Subject)? OpenIdConnectCredentials(
        this ClaimsPrincipal? principal
    )
    {
        ClaimsIdentity? identity = ScopeClaims.FindOpenIdConnectIdentity(principal);
        if (identity is null)
        {
            return null;
        }

        string? authority = identity.FindFirst(JwtRegisteredClaimNames.Iss)?.Value;
        string? subject = identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        return (authority, subject);
    }

    /// <summary>
    /// Gets credentials via <see cref="OpenIdConnectCredentials"/> throwing if they are not present
    /// </summary>
    /// <param name="principal">the authenticated principal</param>
    /// <returns>the user's credentials</returns>
    /// <exception cref="InvalidOperationException">thrown if the credentials are missing from the principal</exception>
    public static (string Authority, string Subject) RequireOpenIdConnectCredentials(
        this ClaimsPrincipal? principal
    ) => principal.OpenIdConnectCredentials() ?? throw new InvalidOperationException();
}
