using FluentValidation;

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
}
