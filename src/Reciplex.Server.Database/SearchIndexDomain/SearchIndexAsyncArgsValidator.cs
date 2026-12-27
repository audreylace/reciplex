using FluentValidation;

namespace Reciplex.Server.SearchExporter;

/// <summary>
/// Validates <see cref="SearchIndexAsyncArgs"/>
/// </summary>
sealed class SearchIndexAsyncArgsValidator : AbstractValidator<SearchIndexAsyncArgs>
{
    /// <summary>
    /// Validator
    /// </summary>
    public SearchIndexAsyncArgsValidator()
    {
        RuleFor(r => r.SearchString)
            .MaximumLength(SearchIndexAsyncArgs.SearchStringMaxLength)
            .NotNull();
        RuleFor(r => r.MaxBooks).GreaterThan(0);
        RuleFor(r => r.Limit).GreaterThan(0);
        RuleFor(r => r.Offset)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(SearchIndexAsyncArgs.MaxOffset);
        RuleFor(r => r.DocumentKinds)
            .Must(list =>
            {
                if (list is null)
                {
                    return true;
                }

                if (list.Any(element => !Enum.IsDefined(element)))
                {
                    return false;
                }

                return true;
            });
    }
}
