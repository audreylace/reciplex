using System.IO;
using System.Reflection;

namespace Reciplex.Server.Mcp.Content;

/// <summary>
/// Provides LLM-focused guidance for authoring Reciplex recipes.
/// </summary>
public static class RecipeAuthoringGuide
{
    private const string ResourceName = "Reciplex.Server.Mcp.Content.RecipeAuthoringGuide.md";

    /// <summary>
    /// The recipe authoring guide in Markdown.
    /// </summary>
    public static string Markdown { get; } = LoadMarkdown();

    /// <summary>
    /// Loads the embedded recipe authoring guide.
    /// </summary>
    /// <returns>the guide text</returns>
    private static string LoadMarkdown()
    {
        Assembly assembly = typeof(RecipeAuthoringGuide).Assembly;
        using Stream stream =
            assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded resource '{ResourceName}' was not found."
            );
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
