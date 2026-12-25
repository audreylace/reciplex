using FluentValidation;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database.UsersDomain;

/// <summary>
/// Validates arguments for creating a user record.
/// </summary>
public sealed class CreateUserArgsValidator : AbstractValidator<CreateUserArgs>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CreateUserArgsValidator" /> class.
    /// </summary>
    public CreateUserArgsValidator()
    {
        RuleFor(args => args.DisplayName)
            .NotEmpty()
            .MaximumLength(UserDbObject.DisplayNameMaxLength);
        RuleFor(args => args.Subject).NotEmpty().MaximumLength(UserDbObject.SubjectMaxLength);
        RuleFor(args => args.Authority).NotEmpty().MaximumLength(UserDbObject.AuthorityMaxLength);
    }
}
