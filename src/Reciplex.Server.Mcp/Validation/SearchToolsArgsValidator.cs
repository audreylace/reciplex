using FluentValidation;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Validation;

/// <summary>
/// Validates <see cref="SearchToolsArgs"/>.
/// </summary>
public sealed class SearchToolsArgsValidator : AbstractValidator<SearchToolsArgs>
{
    /// <summary>
    /// The maximum allowed query length.
    /// </summary>
    private const int MaxQueryLength = 200;

    /// <summary>
    /// The minimum allowed match count.
    /// </summary>
    private const int MinLimit = 1;

    /// <summary>
    /// The maximum allowed match count.
    /// </summary>
    private const int MaxLimit = 10;

    /// <summary>
    /// Initializes a new instance of the <see cref="SearchToolsArgsValidator"/> class.
    /// </summary>
    public SearchToolsArgsValidator()
    {
        RuleFor(args => args.Query)
            .MaximumLength(MaxQueryLength)
            .WithMessage($"Query must be {MaxQueryLength} characters or fewer.");
        RuleFor(args => args.Category)
            .Must(category => category is null || McpToolCategories.IsKnown(category))
            .WithMessage("Unknown category.");
        RuleFor(args => args.Limit)
            .InclusiveBetween(MinLimit, MaxLimit)
            .WithMessage($"Limit must be between {MinLimit} and {MaxLimit}.");
    }
}
