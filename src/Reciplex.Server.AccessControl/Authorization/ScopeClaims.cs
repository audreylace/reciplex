using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Reciplex.Server.AccessControl.Authorization;

/// <summary>
/// Reads normalized scope claims from authenticated principals.
/// </summary>
public static class ScopeClaims
{
    /// <summary>
    /// Gets the normalized scopes granted to a principal with valid OIDC credentials.
    /// </summary>
    /// <param name="principal">the authenticated principal</param>
    /// <param name="grantedScopes">the granted scopes when valid OIDC credentials are present</param>
    /// <returns><c>true</c> when an identity with issuer and subject claims was found; otherwise <c>false</c></returns>
    public static bool TryGetGrantedScopes(
        ClaimsPrincipal? principal,
        out HashSet<string> grantedScopes
    )
    {
        grantedScopes = [];
        ClaimsIdentity? identity = FindOpenIdConnectIdentity(principal);
        if (identity is null)
        {
            return false;
        }

        grantedScopes = identity
            .FindAll(Scopes.ClaimType)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.Ordinal);

        return true;
    }

    internal static ClaimsIdentity? FindOpenIdConnectIdentity(ClaimsPrincipal? principal)
    {
        if (principal is null)
        {
            return null;
        }

        return principal.Identities.FirstOrDefault(identity =>
            !string.IsNullOrWhiteSpace(identity.FindFirst(JwtRegisteredClaimNames.Iss)?.Value)
            && !string.IsNullOrWhiteSpace(identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value)
        );
    }
}
