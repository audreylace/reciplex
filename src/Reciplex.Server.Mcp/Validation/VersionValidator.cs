using FluentValidation;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Validation;

/// <summary>
/// Validates that an observed resource version is present.
/// </summary>
internal sealed class VersionValidator : AbstractValidator<string>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VersionValidator" /> class.
    /// </summary>
    public VersionValidator()
    {
        RuleFor(version => version)
            .NotEmpty()
            .WithMessage("Version is required.")
            .OverridePropertyName("version");
    }

    /// <summary>
    /// Validates an observed resource version, throwing a validation tool error when it is missing.
    /// </summary>
    /// <param name="version">the observed resource version</param>
    public static void ValidateOrThrow(string? version)
    {
        if (version is null)
        {
            throw McpToolException.Validation("Version is required.", "version");
        }

        McpArgumentValidator.ThrowFirstErrorIfInvalid(new VersionValidator().Validate(version));
    }
}
