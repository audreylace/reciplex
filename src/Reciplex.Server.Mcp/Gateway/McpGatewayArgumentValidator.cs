using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.Mcp.Errors;

namespace Reciplex.Server.Mcp.Gateway;

/// <summary>
/// Shared argument validator for gateway tools.
/// </summary>
internal static class McpGatewayArgumentValidator
{
    /// <summary>
    /// Rejects any argument not present in the allowed name list.
    /// </summary>
    /// <param name="context">the current request context</param>
    /// <param name="allowed">the allowed argument names</param>
    public static void RejectUnknownArguments(
        RequestContext<CallToolRequestParams> context,
        params string[] allowed
    )
    {
        IDictionary<string, JsonElement>? arguments = context.Params?.Arguments;
        if (arguments is null)
        {
            return;
        }

        foreach (string key in arguments.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw McpToolException.Validation($"Unknown argument '{key}'.", key);
            }
        }
    }
}
