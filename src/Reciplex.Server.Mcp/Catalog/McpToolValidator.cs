using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;

namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Validates SDK-registered workflow tools before they are added to the catalog.
/// </summary>
internal sealed class McpToolValidator : AbstractValidator<McpServerTool>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="McpToolValidator" /> class.
    /// </summary>
    public McpToolValidator()
    {
        RuleFor(tool => tool.Metadata)
            .Must(static metadata => metadata.OfType<McpToolCategoryAttribute>().Count() == 1)
            .WithMessage(tool =>
                $"MCP workflow tool '{tool.ProtocolTool.Name}' must declare exactly one [McpToolCategory] attribute."
            );

        When(
            tool => tool.Metadata.OfType<McpToolCategoryAttribute>().Count() == 1,
            () =>
            {
                RuleFor(tool => tool.Metadata.OfType<McpToolCategoryAttribute>().First())
                    .Must(static metadata => McpToolCategories.IsKnown(metadata.Category))
                    .WithMessage(tool =>
                    {
                        McpToolCategoryAttribute metadata = tool
                            .Metadata.OfType<McpToolCategoryAttribute>()
                            .First();
                        return $"MCP workflow tool '{tool.ProtocolTool.Name}' has unknown category '{metadata.Category}'.";
                    });
            }
        );

        RuleFor(tool => tool.ProtocolTool.Description)
            .Must(static description => !string.IsNullOrWhiteSpace(description))
            .WithMessage(tool =>
                $"MCP workflow tool '{tool.ProtocolTool.Name}' must declare a non-empty [Description]."
            );

        RuleFor(tool => tool.Metadata)
            .Must(HasAuthorizationRequirements)
            .WithMessage(tool =>
                $"MCP workflow tool '{tool.ProtocolTool.Name}' must declare authorization requirements (for example [RequireMcpScope])."
            );
    }

    /// <summary>
    /// Verifies that there is at least one authorization attribute in <paramref name="metadata"/>
    /// </summary>
    /// <param name="metadata">the set of attributes to search</param>
    /// <returns>result of the check</returns>
    internal static bool HasAuthorizationRequirements(IReadOnlyList<object> metadata) =>
        metadata.Any(static item => item is IAuthorizeData or AuthorizationPolicy)
        || metadata
            .OfType<IAuthorizationRequirementData>()
            .SelectMany(static data => data.GetRequirements())
            .Any();
}
