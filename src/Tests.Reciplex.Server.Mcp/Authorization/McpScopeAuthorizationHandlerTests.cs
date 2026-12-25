using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;

namespace Tests.Reciplex.Server.Mcp.Authorization;

public sealed class McpScopeAuthorizationHandlerTests
{
    [Fact]
    public async Task HandleAsync_PartiallySatisfiedRequirements_LeavesMissingScopesPending()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        McpScopeRequirement write = new(Scopes.BooksWrite);
        ClaimsIdentity identity = new(
            [
                new Claim(JwtRegisteredClaimNames.Iss, "https://issuer.test"),
                new Claim(JwtRegisteredClaimNames.Sub, "test-subject"),
                new Claim(Scopes.ClaimType, Scopes.BooksRead),
            ],
            "Test"
        );
        AuthorizationHandlerContext context = new(
            [read, write],
            new ClaimsPrincipal(identity),
            resource: null
        );

        await new McpScopeAuthorizationHandler(new HttpContextAccessor()).HandleAsync(context);

        Assert.Equal([write], context.PendingRequirements);
        Assert.DoesNotContain(read, context.PendingRequirements);
    }
}
