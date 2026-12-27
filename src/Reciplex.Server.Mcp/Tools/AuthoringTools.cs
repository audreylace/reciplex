using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Content;
using Reciplex.Server.Mcp.Validation;

namespace Reciplex.Server.Mcp.Tools;

/// <summary>
/// Tools for teaching callers how to author recipes.
/// </summary>
[McpServerToolType]
public sealed class AuthoringTools
{
    /// <summary>
    /// Tool names for the MCP tools in this class.
    /// </summary>
    public static class ToolNames
    {
        /// <summary>
        /// The tool name for getting the recipe authoring guide.
        /// </summary>
        public const string GetRecipeAuthoringGuide = "get_recipe_authoring_guide";
    }

    /// <summary>
    /// Gets the recipe authoring guide.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the recipe authoring guide in Markdown</returns>
    [McpServerTool(
        Name = ToolNames.GetRecipeAuthoringGuide,
        Title = "Get recipe authoring guide",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [McpToolCategory(Category = McpToolCategories.Recipes)]
    [RequireMcpScope(Scopes.BooksRead, Scopes.BooksWrite)]
    [Description(
        "Get guidance for authoring Reciplex recipes, including Markdown details, inline ingredient and tool syntax, and list/prose rendering pitfalls. Call before creating or updating recipe details."
    )]
    public static Task<string> GetRecipeAuthoringGuideAsync(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        McpArgumentValidator.RejectUnknownArguments(context);
        return Task.FromResult(RecipeAuthoringGuide.Markdown);
    }
}
