using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FakeItEasy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;
using DatabaseNotFoundResult = Reciplex.Server.Database.Results.NotFoundResult;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class RecipeBooksControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;
    private const long BookId = 10;
    private const string UserKey = "user-key";
    private const string BookKey = "book-key";

    [Fact]
    public async Task GetBookById_ReadOnlyScopeAndDomainEdit_ReturnsMayEditFalse()
    {
        RecipeBooksController controller = CreateController(mayEdit: true, [Scopes.BooksRead]);

        Results<Ok<RecipeBookJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetBookById(BookKey, UserKey, CancellationToken.None);

        Assert.False(Assert.IsType<Ok<RecipeBookJsonResponse>>(result.Result).Value!.MayEdit);
    }

    [Fact]
    public async Task GetBookById_BooksWriteScopeAndDomainEdit_ReturnsMayEditTrue()
    {
        RecipeBooksController controller = CreateController(
            mayEdit: true,
            [Scopes.BooksRead, Scopes.BooksWrite]
        );

        Results<Ok<RecipeBookJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetBookById(BookKey, UserKey, CancellationToken.None);

        Assert.True(Assert.IsType<Ok<RecipeBookJsonResponse>>(result.Result).Value!.MayEdit);
    }

    [Fact]
    public async Task GetBookById_BooksWriteScopeAndDomainDenied_ReturnsMayEditFalse()
    {
        RecipeBooksController controller = CreateController(
            mayEdit: false,
            [Scopes.BooksRead, Scopes.BooksWrite]
        );

        Results<Ok<RecipeBookJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetBookById(BookKey, UserKey, CancellationToken.None);

        Assert.False(Assert.IsType<Ok<RecipeBookJsonResponse>>(result.Result).Value!.MayEdit);
    }

    private static RecipeBooksController CreateController(
        bool mayEdit,
        IReadOnlyCollection<string> scopes
    )
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong(BookKey)).Returns(BookId);
        A.CallTo(() => stringIdProvider.AsLong(UserKey)).Returns(UserId);
        A.CallTo(() => stringIdProvider.AsString(BookId)).Returns(BookKey);
        A.CallTo(() => stringIdProvider.AsString(UserId)).Returns(UserKey);

        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        RecipeBookDao book = new()
        {
            Id = BookId,
            Name = "Alice's Book",
            ShortDescription = "Book description",
            OwningUserId = UserId,
            Created = Instant.FromUtc(2025, 1, 1, 0, 0),
            LastModified = Instant.FromUtc(2025, 1, 2, 0, 0),
            ConcurrencyTag = "tag",
            MayEditBook = mayEdit,
            MayDeleteBook = true,
            MayShareBook = true,
            MayManageAccess = true,
            ShareKey = "share-key",
        };
        DatabaseResultVariant<SuccessResult<RecipeBookDao>, DatabaseNotFoundResult> getResult =
            new SuccessResult<RecipeBookDao>(book);
        A.CallTo(() =>
                recipeBooksService.GetRecipeBookAsync(BookId, UserId, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(getResult));

        return new RecipeBooksController(recipeBooksService, stringIdProvider)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateContext(scopes) },
        };
    }

    private static DefaultHttpContext CreateContext(IReadOnlyCollection<string> scopes)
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

        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            RequestServices = new ServiceCollection()
                .AddSingleton(usersService)
                .BuildServiceProvider(),
        };
    }
}
