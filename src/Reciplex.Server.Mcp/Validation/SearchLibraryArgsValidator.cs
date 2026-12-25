using FluentValidation;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.SearchExporter;

namespace Reciplex.Server.Mcp.Validation;

/// <summary>
/// Validates <see cref="SearchLibraryArgs"/>.
/// </summary>
public sealed class SearchLibraryArgsValidator : AbstractValidator<SearchLibraryArgs>
{
    /// <summary>
    /// The minimum allowed page size.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed page size.
    /// </summary>
    private const int MaxLimit = 100;

    /// <summary>
    /// The minimum number of supplied book keys.
    /// </summary>
    private const int MinBookKeys = 1;

    /// <summary>
    /// The maximum number of supplied book keys.
    /// </summary>
    private const int MaxBookKeys = 100;

    /// <summary>
    /// The minimum number of supplied result kinds.
    /// </summary>
    private const int MinKinds = 1;

    /// <summary>
    /// The maximum number of supplied result kinds.
    /// </summary>
    private const int MaxKinds = 2;

    /// <summary>
    /// Initializes a new instance of the <see cref="SearchLibraryArgsValidator"/> class.
    /// </summary>
    public SearchLibraryArgsValidator()
    {
        RuleFor(args => args.Query)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Query is required.")
            .Must(query => !string.IsNullOrWhiteSpace(query))
            .WithMessage("Query must not be blank.")
            .MaximumLength(SearchIndexAsyncArgs.SearchStringMaxLength)
            .WithMessage(
                $"Query must be {SearchIndexAsyncArgs.SearchStringMaxLength} characters or fewer."
            );
        RuleFor(args => args.Limit)
            .InclusiveBetween(MinLimit, MaxLimit)
            .WithMessage($"Limit must be between {MinLimit} and {MaxLimit}.");
        RuleFor(args => args.Offset)
            .InclusiveBetween(0, SearchIndexAsyncArgs.MaxOffset)
            .WithMessage($"Offset must be between 0 and {SearchIndexAsyncArgs.MaxOffset}.");
        RuleFor(args => args.BookKeys)
            .Must(bookKeys =>
                bookKeys is null || bookKeys.Length is >= MinBookKeys and <= MaxBookKeys
            )
            .WithMessage(
                $"Book keys must contain between {MinBookKeys} and {MaxBookKeys} entries."
            );
        RuleFor(args => args.Kinds)
            .Must(kinds => kinds is null || kinds.Length is >= MinKinds and <= MaxKinds)
            .WithMessage($"Kinds must contain between {MinKinds} and {MaxKinds} entries.")
            .Must(kinds => kinds is null || kinds.All(kind => kind is "recipe" or "book"))
            .WithMessage("Kinds must be recipe or book.")
            .Must(kinds =>
                kinds is null || kinds.Distinct(StringComparer.Ordinal).Count() == kinds.Length
            )
            .WithMessage("Kinds must not contain duplicates.");
    }
}
