using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.AccessControl.Authorization;

public sealed class HttpContextExtensionsTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;

    [Fact]
    public void RequestHasRequiredScopes_WithRepeatedScopeClaims_ReturnsAllowed()
    {
        DefaultHttpContext context = CreateContext([
            Scopes.BooksRead,
            Scopes.BooksWrite,
            Scopes.UsersWrite,
        ]);

        RequestAccessResult result = context.RequestHasRequiredScopes(
            Scopes.BooksRead,
            Scopes.BooksWrite,
            Scopes.UsersWrite
        );

        Assert.Equal(RequestAccessResult.Allowed, result);
    }

    [Fact]
    public void RequestHasRequiredScopes_WithPartialScopeMatch_ReturnsMissingScope()
    {
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);

        RequestAccessResult result = context.RequestHasRequiredScopes(
            Scopes.BooksRead,
            Scopes.BooksWrite
        );

        Assert.Equal(RequestAccessResult.MissingScope, result);
    }

    [Fact]
    public void RequiredScopesForChallenge_AfterScopeFailure_ReturnsRequiredScopes()
    {
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);

        context.RequestHasRequiredScopes(Scopes.BooksRead, Scopes.BooksWrite);

        string[]? requiredScopes = context.RequiredScopesForChallenge();
        Assert.NotNull(requiredScopes);
        Assert.Equal([Scopes.BooksRead, Scopes.BooksWrite], requiredScopes);
    }

    [Fact]
    public void RequestHasRequiredScopes_WithNoScopeClaims_ReturnsMissingScope()
    {
        DefaultHttpContext context = CreateContext([]);

        RequestAccessResult result = context.RequestHasRequiredScopes(Scopes.BooksRead);

        Assert.Equal(RequestAccessResult.MissingScope, result);
    }

    [Fact]
    public void RequestHasRequiredScopes_WithoutCredentials_ReturnsDenied()
    {
        DefaultHttpContext context = new() { User = new ClaimsPrincipal(new ClaimsIdentity()) };

        RequestAccessResult result = context.RequestHasRequiredScopes(Scopes.BooksRead);

        Assert.Equal(RequestAccessResult.Denied, result);
    }

    [Fact]
    public void RequestHasRequiredScopes_WithNoRequiredScopes_ReturnsMissingScope()
    {
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);

        RequestAccessResult result = context.RequestHasRequiredScopes();

        Assert.Equal(RequestAccessResult.MissingScope, result);
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_MissingScope_ReturnsMissingScopeWithoutAccountCheck()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.UsersRead], usersService);

        RequestAccessResult result = await context.RequestHasAccessToUserKey(
            UserId,
            Scopes.BooksWrite,
            CancellationToken.None
        );

        Assert.Equal(RequestAccessResult.MissingScope, result);
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    A<string>._,
                    A<string>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_MultipleScopesMissingOne_ReturnsMissingScopeWithoutAccountCheck()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.TrashRead], usersService);

        RequestAccessResult result = await context.RequestHasAccessToUserKey(
            UserId,
            [Scopes.TrashRead, Scopes.TrashRestore],
            CancellationToken.None
        );

        Assert.Equal(RequestAccessResult.MissingScope, result);
        string[]? requiredScopes = context.RequiredScopesForChallenge();
        Assert.NotNull(requiredScopes);
        Assert.Equal([Scopes.TrashRead, Scopes.TrashRestore], requiredScopes);
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    A<string>._,
                    A<string>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_WithAuthorizedAccount_ReturnsAllowed()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > successResult = new SuccessResult<UserDao>(
            new()
            {
                Id = UserId,
                DisplayName = "User",
                ConcurrencyTag = "tag",
            }
        );
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    Subject,
                    UserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(successResult));
        DefaultHttpContext context = CreateContext([Scopes.BooksRead], usersService);

        RequestAccessResult result = await context.RequestHasAccessToUserKey(
            UserId,
            Scopes.BooksRead,
            CancellationToken.None
        );

        Assert.Equal(RequestAccessResult.Allowed, result);
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_ForbiddenAccount_ReturnsDenied()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > failureResult = new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    Subject,
                    UserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(failureResult));
        DefaultHttpContext context = CreateContext([Scopes.BooksRead], usersService);

        RequestAccessResult result = await context.RequestHasAccessToUserKey(
            UserId,
            Scopes.BooksRead,
            CancellationToken.None
        );

        Assert.Equal(RequestAccessResult.Denied, result);
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_MissingAccount_ReturnsDenied()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > failureResult = new UserNotFoundResult(UserId);
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    Subject,
                    UserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(failureResult));
        DefaultHttpContext context = CreateContext([Scopes.BooksRead], usersService);

        RequestAccessResult result = await context.RequestHasAccessToUserKey(
            UserId,
            Scopes.BooksRead,
            CancellationToken.None
        );

        Assert.Equal(RequestAccessResult.Denied, result);
    }

    private static DefaultHttpContext CreateContext(
        IReadOnlyCollection<string> scopeClaims,
        IUsersService? usersService = null
    )
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Iss, Authority),
            new(JwtRegisteredClaimNames.Sub, Subject),
        ];
        claims.AddRange(scopeClaims.Select(scope => new Claim(Scopes.ClaimType, scope)));

        DefaultHttpContext context = new()
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
        };

        if (usersService is not null)
        {
            context.RequestServices = new ServiceCollection()
                .AddSingleton(usersService)
                .BuildServiceProvider();
        }

        return context;
    }
}
