using Microsoft.Extensions.Hosting;
using Reciplex.Server.Mcp.Catalog;

namespace Reciplex.Server.Mcp.Search;

/// <summary>
/// Initializes the in-memory MCP tool search index at application startup.
/// </summary>
/// <param name="catalog">the workflow tool catalog</param>
/// <param name="searchIndex">the search index to initialize</param>
public sealed class McpToolSearchIndexInitializer(
    McpToolCatalog catalog,
    McpToolSearchIndex searchIndex
) : IHostedService
{
    /// <summary>
    /// Loads the catalog entries into the search index.
    /// </summary>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>a task representing the initialization</returns>
    public Task StartAsync(CancellationToken cancellationToken) =>
        searchIndex.InitializeAsync(catalog.Entries, cancellationToken);

    /// <summary>
    /// Stops the hosted service.
    /// </summary>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>a completed task</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
