using Microsoft.Extensions.Hosting;

namespace Reciplex.Server.Mcp.Catalog;

/// <summary>
/// Constructs the tool catalog during startup so validation fails fast.
/// </summary>
internal sealed class McpCatalogStartupValidator : IHostedService
{
    public McpCatalogStartupValidator(McpToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
