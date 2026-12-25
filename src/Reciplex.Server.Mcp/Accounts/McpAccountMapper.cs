using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp.Models;

namespace Reciplex.Server.Mcp.Accounts;

/// <summary>
/// Maps user domain objects to MCP account result shapes.
/// </summary>
/// <param name="stringIdProvider">maps user ids to opaque account keys</param>
public sealed class McpAccountMapper(IStringIdProvider stringIdProvider)
{
    /// <summary>
    /// Maps a user to its MCP account summary.
    /// </summary>
    /// <param name="user">the user domain object</param>
    /// <returns>the MCP account summary</returns>
    public AccountSummary Map(UserDao user) =>
        new()
        {
            AccountKey = stringIdProvider.AsString(user.Id),
            DisplayName = user.DisplayName,
            Version = user.ConcurrencyTag,
        };
}
