using FluentValidation;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Validates that an observed account version is present.
/// </summary>
internal sealed class AccountVersionValidator : AbstractValidator<string>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AccountVersionValidator" /> class.
    /// </summary>
    public AccountVersionValidator()
    {
        RuleFor(version => version)
            .NotEmpty()
            .WithMessage("Version is required.")
            .OverridePropertyName("version");
    }
}
