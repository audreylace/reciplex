using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.AccessControl.AccessControl;

public sealed class HttpContextExtensionsTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;

    [Fact]
    public void RequestHasRequiredScopes_AllowsRepeatedScopeClaims()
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
    public void RequestHasRequiredScopes_RejectsPartialScopeMatch()
    {
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);

        RequestAccessResult result = context.RequestHasRequiredScopes(
            Scopes.BooksRead,
            Scopes.BooksWrite
        );

        Assert.Equal(RequestAccessResult.MissingScope, result);
        string[]? requiredScopes = context.RequiredScopesForChallenge();
        Assert.NotNull(requiredScopes);
        Assert.Equal([Scopes.BooksRead, Scopes.BooksWrite], requiredScopes);
    }

    [Fact]
    public void RequestHasRequiredScopes_RejectsCookieWithoutScopes()
    {
        DefaultHttpContext context = CreateContext([]);

        RequestAccessResult result = context.RequestHasRequiredScopes(Scopes.BooksRead);

        Assert.Equal(RequestAccessResult.MissingScope, result);
    }

    [Fact]
    public void RequestHasRequiredScopes_RejectsPrincipalWithoutCredentials()
    {
        DefaultHttpContext context = new() { User = new ClaimsPrincipal(new ClaimsIdentity()) };

        RequestAccessResult result = context.RequestHasRequiredScopes(Scopes.BooksRead);

        Assert.Equal(RequestAccessResult.Denied, result);
    }

    [Fact]
    public void RequestHasRequiredScopes_RejectsEmptyRequiredScopes()
    {
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);

        RequestAccessResult result = context.RequestHasRequiredScopes();

        Assert.Equal(RequestAccessResult.MissingScope, result);
    }

    [Fact]
    public async Task RequestHasAccessToUserKey_RejectsMissingScopeBeforeAccountCheck()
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
    public async Task RequestHasAccessToUserKey_AllowsWhenScopeAndAccountMatch()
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestHasAccessToUserKey_DeniesWhenAccountCheckFails(bool forbidden)
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > failureResult = forbidden ? new ForbiddenResult() : new UserNotFoundResult(UserId);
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
