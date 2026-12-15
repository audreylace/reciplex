using Microsoft.Extensions.Options;

namespace Reciplex.Server.Host.Options;

/// <summary>
/// Validates <see cref="ReciplexJwtOptions"/> when JWT authentication is enabled.
/// </summary>
internal sealed class ReciplexJwtOptionsValidator : IValidateOptions<ReciplexJwtOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ReciplexJwtOptions options)
    {
        if (!options.Enable)
        {
            return ValidateOptionsResult.Success;
        }

        List<string> failures = [];

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Reciplex:Jwt:Audience is required when JWT authentication is enabled.");
        }

        if (options.ClockSkewSeconds < 0 || options.ClockSkewSeconds > 300)
        {
            failures.Add(
                "Reciplex:Jwt:ClockSkewSeconds must be between 0 and 300 when JWT authentication is enabled."
            );
        }

        if (options.AllowedAlgorithms is null || options.AllowedAlgorithms.Length == 0)
        {
            failures.Add(
                "Reciplex:Jwt:AllowedAlgorithms must contain at least one asymmetric signing algorithm when JWT authentication is enabled."
            );
        }
        else
        {
            foreach (string algorithm in options.AllowedAlgorithms)
            {
                if (!ReciplexJwtOptions.DefaultAllowedAlgorithms.Contains(algorithm))
                {
                    failures.Add(
                        $"Reciplex:Jwt:AllowedAlgorithms contains unsupported or non-asymmetric algorithm '{algorithm}'."
                    );
                }
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
