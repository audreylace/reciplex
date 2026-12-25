using Reciplex.Server.Database.Results;

namespace Reciplex.Server.Mcp.Errors;

/// <summary>
/// Maps stale resource mutations to version-conflict tool errors.
/// </summary>
internal static class McpConflictMapper
{
    /// <summary>
    /// Maps a stale resource mutation using the conflict's tag or a fallback read.
    /// </summary>
    /// <param name="resource">the resource name used in conflict details</param>
    /// <param name="key">the opaque resource key</param>
    /// <param name="notFoundMessage">the message when the resource is no longer readable</param>
    /// <param name="conflict">the domain conflict result</param>
    /// <param name="readCurrentTagAsync">reads the current concurrency tag when the conflict lacks one</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>the version-conflict exception, or not-found when unreadable</returns>
    public static async Task<McpToolException> MapAsync(
        string resource,
        string key,
        string notFoundMessage,
        ConflictResult conflict,
        Func<CancellationToken, Task<string?>> readCurrentTagAsync,
        CancellationToken cancellationToken
    )
    {
        if (conflict.CurrentConcurrencyTag is { } currentConcurrencyTag)
        {
            return McpToolException.VersionConflict(resource, key, currentConcurrencyTag);
        }

        string? currentTag = await readCurrentTagAsync(cancellationToken);
        return currentTag is not null
            ? McpToolException.VersionConflict(resource, key, currentTag)
            : McpToolException.NotFound(notFoundMessage);
    }
}
