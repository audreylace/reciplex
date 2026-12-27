using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;

namespace Tests.Reciplex.Server.Mcp.Authorization;

public sealed class McpScopeAuthorizationHandlerTests
{
    private const string RequiredScopesItemKey = "Reciplex.RequiredScopes";

    [Fact]
    public async Task HandleAsync_PartiallySatisfiedRequirements_LeavesMissingScopesPending()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        McpScopeRequirement write = new(Scopes.BooksWrite);
        AuthorizationHandlerContext context = new(
            [read, write],
            CreatePrincipal(Scopes.BooksRead),
            resource: null
        );
        DefaultHttpContext httpContext = new();
        McpScopeAuthorizationHandler handler = new(
            new HttpContextAccessor { HttpContext = httpContext }
        );

        await handler.HandleAsync(context);

        Assert.Equal([write], context.PendingRequirements);
        Assert.DoesNotContain(read, context.PendingRequirements);
        Assert.Equal(
            [Scopes.BooksWrite],
            Assert.IsType<string[]>(httpContext.Items[RequiredScopesItemKey])
        );
    }

    [Fact]
    public async Task HandleAsync_AllScopesGranted_SucceedsAllRequirementsWithoutRecording()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        McpScopeRequirement write = new(Scopes.BooksWrite);
        AuthorizationHandlerContext context = new(
            [read, write],
            CreatePrincipal(Scopes.BooksRead, Scopes.BooksWrite),
            resource: null
        );
        DefaultHttpContext httpContext = new();
        McpScopeAuthorizationHandler handler = new(
            new HttpContextAccessor { HttpContext = httpContext }
        );

        await handler.HandleAsync(context);

        Assert.Empty(context.PendingRequirements);
        Assert.False(httpContext.Items.ContainsKey(RequiredScopesItemKey));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task HandleAsync_PrincipalWithoutOidcCredentials_DoesNotSucceedRequirements(
        bool includeIssuer,
        bool includeSubject
    )
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        List<Claim> claims = [new(Scopes.ClaimType, Scopes.BooksRead)];
        if (includeIssuer)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Iss, "https://issuer.test"));
        }

        if (includeSubject)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Sub, "test-subject"));
        }

        AuthorizationHandlerContext context = new(
            [read],
            new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            resource: null
        );
        DefaultHttpContext httpContext = new();
        McpScopeAuthorizationHandler handler = new(
            new HttpContextAccessor { HttpContext = httpContext }
        );

        await handler.HandleAsync(context);

        Assert.Equal([read], context.PendingRequirements);
        Assert.False(httpContext.Items.ContainsKey(RequiredScopesItemKey));
    }

    [Fact]
    public async Task HandleAsync_NonMcpRequirement_LeavesRequirementPending()
    {
        TestRequirement other = new();
        AuthorizationHandlerContext context = new(
            [other],
            CreatePrincipal(Scopes.BooksRead),
            resource: null
        );
        DefaultHttpContext httpContext = new();
        McpScopeAuthorizationHandler handler = new(
            new HttpContextAccessor { HttpContext = httpContext }
        );

        await handler.HandleAsync(context);

        Assert.Equal([other], context.PendingRequirements);
        Assert.False(httpContext.Items.ContainsKey(RequiredScopesItemKey));
    }

    [Fact]
    public async Task HandleAsync_NonMcpAndMcpRequirements_OnlyEvaluatesMcpRequirement()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        TestRequirement other = new();
        AuthorizationHandlerContext context = new(
            [read, other],
            CreatePrincipal(Scopes.BooksRead),
            resource: null
        );

        await new McpScopeAuthorizationHandler(new HttpContextAccessor()).HandleAsync(context);

        Assert.Equal([other], context.PendingRequirements);
    }

    [Fact]
    public async Task HandleAsync_NullHttpContext_DoesNotThrowAndLeavesMissingPending()
    {
        McpScopeRequirement read = new(Scopes.BooksRead);
        McpScopeRequirement write = new(Scopes.BooksWrite);
        AuthorizationHandlerContext context = new(
            [read, write],
            CreatePrincipal(Scopes.BooksRead),
            resource: null
        );
        McpScopeAuthorizationHandler handler = new(new HttpContextAccessor { HttpContext = null });

        await handler.HandleAsync(context);

        Assert.Equal([write], context.PendingRequirements);
    }

    [Fact]
    public async Task HandleAsync_MultipleMissingScopes_RecordsAllMissingScopesDistinctly()
    {
        McpScopeRequirement write = new(Scopes.BooksWrite);
        McpScopeRequirement manage = new(Scopes.BookAccessManage);
        AuthorizationHandlerContext context = new(
            [write, write, manage],
            CreatePrincipal(Scopes.BooksRead),
            resource: null
        );
        DefaultHttpContext httpContext = new();
        McpScopeAuthorizationHandler handler = new(
            new HttpContextAccessor { HttpContext = httpContext }
        );

        await handler.HandleAsync(context);

        Assert.Equal(
            [Scopes.BooksWrite, Scopes.BookAccessManage],
            Assert.IsType<string[]>(httpContext.Items[RequiredScopesItemKey])
        );
    }

    private static ClaimsPrincipal CreatePrincipal(params string[] scopes)
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Iss, "https://issuer.test"),
            new(JwtRegisteredClaimNames.Sub, "test-subject"),
            .. scopes.Select(scope => new Claim(Scopes.ClaimType, scope)),
        ];
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private sealed class TestRequirement : IAuthorizationRequirement;
}
