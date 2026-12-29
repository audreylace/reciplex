using System.IO;
using System.Reflection;

namespace Reciplex.Server.Mcp.Content;

/// <summary>
/// Provides LLM-focused instructions for using the Reciplex MCP server.
/// </summary>
public static class ServerInstructions
{
    private const string ResourceName = "Reciplex.Server.Mcp.Content.ServerInstructions.md";

    /// <summary>
    /// The MCP server instructions in Markdown.
    /// </summary>
    public static string Markdown { get; } = LoadMarkdown();

    /// <summary>
    /// Loads the embedded MCP server instructions.
    /// </summary>
    /// <returns>the instructions text</returns>
    private static string LoadMarkdown()
    {
        Assembly assembly = typeof(ServerInstructions).Assembly;
        using Stream stream =
            assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded resource '{ResourceName}' was not found."
            );
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
