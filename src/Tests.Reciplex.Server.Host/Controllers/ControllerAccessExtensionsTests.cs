using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Host.Controllers;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class ControllerAccessExtensionsTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;

    [Fact]
    public async Task CheckUserAccessAsync_InvalidUserKey_ReturnsDeniedWithoutAuthorizationCheck()
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong("bad")).Returns((long?)null);
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.UsersRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "bad",
            Scopes.UsersRead,
            CancellationToken.None
        );

        Assert.Equal(0, result.UserId);
        Assert.Equal(RequestAccessResult.Denied, result.Access);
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
    public async Task CheckUserAccessAsync_NegativeUserId_ReturnsDeniedWithoutAuthorizationCheck()
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong("negative")).Returns(-1L);
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.UsersRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "negative",
            Scopes.UsersRead,
            CancellationToken.None
        );

        Assert.Equal(0, result.UserId);
        Assert.Equal(RequestAccessResult.Denied, result.Access);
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
    public async Task CheckUserAccessAsync_MissingScope_ReturnsMissingScope()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider("key-42", UserId);
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.UsersRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "key-42",
            Scopes.BooksWrite,
            CancellationToken.None
        );

        Assert.Equal(UserId, result.UserId);
        Assert.Equal(RequestAccessResult.MissingScope, result.Access);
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
    public async Task CheckUserAccessAsync_MultipleScopesMissingOne_ReturnsMissingScopeAndRecordsAllRequiredScopes()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider("key-42", UserId);
        IUsersService usersService = A.Fake<IUsersService>();
        DefaultHttpContext context = CreateContext([Scopes.TrashRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "key-42",
            [Scopes.TrashRead, Scopes.TrashRestore],
            CancellationToken.None
        );

        Assert.Equal(UserId, result.UserId);
        Assert.Equal(RequestAccessResult.MissingScope, result.Access);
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
    public async Task CheckUserAccessAsync_AuthorizedUser_ReturnsAllowed()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider("key-42", UserId);
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > authorization = new SuccessResult<UserDao>(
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
            .Returns(Task.FromResult(authorization));
        DefaultHttpContext context = CreateContext([Scopes.BooksRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "key-42",
            Scopes.BooksRead,
            CancellationToken.None
        );

        Assert.Equal(UserId, result.UserId);
        Assert.Equal(RequestAccessResult.Allowed, result.Access);
    }

    [Fact]
    public async Task CheckUserAccessAsync_ForbiddenUser_ReturnsDenied()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider("key-42", UserId);
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > authorization = new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    Subject,
                    UserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(authorization));
        DefaultHttpContext context = CreateContext([Scopes.BooksRead], usersService);

        UserAccessResult result = await context.CheckUserAccessAsync(
            stringIdProvider,
            "key-42",
            Scopes.BooksRead,
            CancellationToken.None
        );

        Assert.Equal(UserId, result.UserId);
        Assert.Equal(RequestAccessResult.Denied, result.Access);
    }

    private static IStringIdProvider CreateStringIdProvider(string key, long userId)
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong(key)).Returns(userId);
        return stringIdProvider;
    }

    private static DefaultHttpContext CreateContext(
        IReadOnlyCollection<string> scopeClaims,
        IUsersService usersService
    )
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Iss, Authority),
            new(JwtRegisteredClaimNames.Sub, Subject),
        ];
        claims.AddRange(scopeClaims.Select(scope => new Claim(Scopes.ClaimType, scope)));

        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            RequestServices = new ServiceCollection()
                .AddSingleton(usersService)
                .BuildServiceProvider(),
        };
    }
}
