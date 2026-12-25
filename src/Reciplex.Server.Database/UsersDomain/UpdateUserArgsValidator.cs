using FluentValidation;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database.UsersDomain;

/// <summary>
/// Validates arguments for updating a user record.
/// </summary>
public sealed class UpdateUserArgsValidator : AbstractValidator<UpdateUserArgs>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateUserArgsValidator" /> class.
    /// </summary>
    public UpdateUserArgsValidator()
    {
        RuleFor(args => args.DisplayName)
            .NotEmpty()
            .MaximumLength(UserDbObject.DisplayNameMaxLength);
    }
}
