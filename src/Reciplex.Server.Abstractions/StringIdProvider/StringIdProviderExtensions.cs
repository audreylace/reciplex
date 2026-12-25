namespace Reciplex.Server.Abstractions.StringIdProvider;

/// <summary>
/// Extension methods for <see cref="IStringIdProvider"/>.
/// </summary>
public static class StringIdProviderExtensions
{
    /// <summary>
    /// Decodes a key and returns the id only when it represents a non-negative value.
    /// </summary>
    /// <param name="stringIdProvider">the string id provider</param>
    /// <param name="id">the key string to decode</param>
    /// <returns>the decoded non-negative id, or null when invalid</returns>
    public static long? AsNonNegativeLong(this IStringIdProvider stringIdProvider, string id) =>
        stringIdProvider.AsLong(id) is long value && value >= 0 ? value : null;
}
