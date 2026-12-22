using Microsoft.Extensions.Primitives;

namespace Reciplex.Server.Mcp;

/// <summary>
/// Extensions for working with <see cref="StringValues"/>.
/// </summary>
public static class StringValuesExtensions
{
    /// <summary>
    /// Reads a single non-empty header value.
    /// </summary>
    /// <param name="values">the header values supplied by the request</param>
    /// <param name="value">the single header value when valid, or an empty string otherwise</param>
    /// <returns><c>true</c> when exactly one non-empty value is present; otherwise <c>false</c></returns>
    public static bool TryGetSingleHeaderValue(this StringValues values, out string value)
    {
        value = "";
        if (values.Count != 1)
        {
            return false;
        }

        string? singleValue = values[0];
        if (string.IsNullOrWhiteSpace(singleValue))
        {
            return false;
        }

        value = singleValue;
        return true;
    }
}
