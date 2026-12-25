using Microsoft.AspNetCore.Authorization;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;

namespace Tests.Reciplex.Server.Mcp.Authorization;

public sealed class RequireMcpScopeAttributeTests
{
    [Fact]
    public void GetRequirements_MultipleScopes_ReturnsRequirementPerScope()
    {
        RequireMcpScopeAttribute attribute = new(Scopes.BooksRead, Scopes.UsersRead);

        IAuthorizationRequirement[] requirements = attribute.GetRequirements().ToArray();

        Assert.Equal(
            [Scopes.BooksRead, Scopes.UsersRead],
            requirements.Cast<McpScopeRequirement>().Select(requirement => requirement.Scope)
        );
    }
}
