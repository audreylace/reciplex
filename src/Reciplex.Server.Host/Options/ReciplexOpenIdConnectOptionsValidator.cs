using Microsoft.Extensions.Options;

namespace Reciplex.Server.Host.Options;

/// <summary>
/// Validates <see cref="ReciplexOpenIdConnectOptions"/> when OIDC is enabled.
/// </summary>
internal sealed class ReciplexOpenIdConnectOptionsValidator
    : IValidateOptions<ReciplexOpenIdConnectOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(
        string? name,
        ReciplexOpenIdConnectOptions options
    )
    {
        if (!options.Enable)
        {
            return ValidateOptionsResult.Success;
        }

        List<string> failures = [];

        Uri? authority = ParseUri(
            options.Authority,
            "Reciplex:Oidc:Authority",
            true,
            failures
        );

        if (
            authority is not null
            && string.Equals(
                authority.Scheme,
                Uri.UriSchemeHttp,
                StringComparison.OrdinalIgnoreCase
            )
            && !options.InsecureDisableHttps
        )
        {
            failures.Add(
                "Reciplex:Oidc:Authority uses HTTP but InsecureDisableHttps is not enabled."
            );
        }

        if (!string.IsNullOrWhiteSpace(options.BackChannelHostOverride))
        {
            Uri? backChannelOverride = ParseUri(
                options.BackChannelHostOverride,
                "Reciplex:Oidc:BackChannelHostOverride",
                false,
                failures
            );

            if (
                authority is not null
                && backChannelOverride is not null
                && string.Equals(
                    authority.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase
                )
                && string.Equals(
                    backChannelOverride.Scheme,
                    Uri.UriSchemeHttp,
                    StringComparison.OrdinalIgnoreCase
                )
                && !options.InsecureDisableHttps
            )
            {
                failures.Add(
                    "Reciplex:Oidc:BackChannelHostOverride downgrades HTTPS to HTTP but InsecureDisableHttps is not enabled."
                );
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static Uri? ParseUri(
        string? value,
        string key,
        bool allowPath,
        List<string> failures
    )
    {
        if (string.IsNullOrWhiteSpace(value) || value != value.Trim())
        {
            failures.Add($"{key} must be an absolute HTTP or HTTPS URI.");
            return null;
        }

        if (
            !Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || !(
                string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    uri.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || value.Contains('?')
            || value.Contains('#')
            || uri.Host.Contains('*')
            || uri.Host.Contains('?')
            || (!allowPath && uri.AbsolutePath != "/")
        )
        {
            failures.Add(
                allowPath
                    ? $"{key} must be an absolute HTTP or HTTPS URI without userinfo, query, fragment, or wildcard host."
                    : $"{key} must be an absolute HTTP or HTTPS origin without userinfo, query, fragment, wildcard host, or path."
            );
            return null;
        }

        return uri;
    }
}
