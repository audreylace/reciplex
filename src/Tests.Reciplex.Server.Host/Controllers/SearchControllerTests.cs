using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;
using Reciplex.Server.SearchExporter;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class SearchControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;
    private const string UserKey = "user-key";

    [Fact]
    public async Task GetEnabled_SearchEnabledAndBooksReadScope_ReturnsEnabledTrue()
    {
        SearchController controller = CreateController(enabled: true, [Scopes.BooksRead]);

        SearchEnabledJsonResponse result = (
            await controller.GetEnabled(UserKey, CancellationToken.None)
        ).Value!;

        Assert.True(result.Enabled);
    }

    [Fact]
    public async Task GetEnabled_SearchDisabledAndBooksReadScope_ReturnsEnabledFalse()
    {
        SearchController controller = CreateController(enabled: false, [Scopes.BooksRead]);

        SearchEnabledJsonResponse result = (
            await controller.GetEnabled(UserKey, CancellationToken.None)
        ).Value!;

        Assert.False(result.Enabled);
    }

    [Fact]
    public async Task GetEnabled_MissingBooksReadScope_ReturnsEnabledFalse()
    {
        SearchController controller = CreateController(enabled: true, []);

        SearchEnabledJsonResponse result = (
            await controller.GetEnabled(UserKey, CancellationToken.None)
        ).Value!;

        Assert.False(result.Enabled);
    }

    [Fact]
    public async Task GetEnabled_UserAccessDenied_ReturnsEnabledFalse()
    {
        SearchController controller = CreateController(
            enabled: true,
            [Scopes.BooksRead],
            accessAllowed: false
        );

        SearchEnabledJsonResponse result = (
            await controller.GetEnabled(UserKey, CancellationToken.None)
        ).Value!;

        Assert.False(result.Enabled);
    }

    private static SearchController CreateController(
        bool enabled,
        IReadOnlyCollection<string> scopes,
        bool accessAllowed = true
    )
    {
        ISearchIndexFacade searchIndexFacade = A.Fake<ISearchIndexFacade>();
        A.CallTo(() => searchIndexFacade.IsEnabled()).Returns(enabled);

        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong(UserKey)).Returns(UserId);

        return new SearchController(searchIndexFacade, stringIdProvider)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateContext(scopes, accessAllowed),
            },
        };
    }

    private static DefaultHttpContext CreateContext(
        IReadOnlyCollection<string> scopes,
        bool accessAllowed
    )
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Iss, Authority),
            new(JwtRegisteredClaimNames.Sub, Subject),
        ];
        claims.AddRange(scopes.Select(scope => new Claim(Scopes.ClaimType, scope)));

        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<
            SuccessResult<UserDao>,
            UserNotFoundResult,
            ForbiddenResult
        > authorization = accessAllowed
            ? new SuccessResult<UserDao>(
                new()
                {
                    Id = UserId,
                    DisplayName = "User",
                    ConcurrencyTag = "tag",
                }
            )
            : new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    Subject,
                    UserId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(authorization));

        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            RequestServices = new ServiceCollection()
                .AddSingleton(usersService)
                .BuildServiceProvider(),
        };
    }
}
