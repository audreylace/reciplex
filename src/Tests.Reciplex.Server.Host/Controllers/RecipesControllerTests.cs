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
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Host;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;
using ConflictResult = Reciplex.Server.Database.Results.ConflictResult;
using DatabaseNotFoundResult = Reciplex.Server.Database.Results.NotFoundResult;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class RecipesControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;
    private const long RecipeId = 20;
    private const long BookId = 10;
    private const string UserKey = "user-key";
    private const string RecipeKey = "recipe-key";

    [Fact]
    public async Task GetRecipeById_ReadOnlyScopeAndDomainEdit_ReturnsMayEditFalse()
    {
        RecipesController controller = CreateController(mayEdit: true, [Scopes.BooksRead]);

        Results<Ok<RecipeJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetRecipeById(RecipeKey, UserKey, CancellationToken.None);

        Assert.False(Assert.IsType<Ok<RecipeJsonResponse>>(result.Result).Value!.MayEdit);
    }

    [Fact]
    public async Task GetRecipeById_BooksWriteScopeAndDomainEdit_ReturnsMayEditTrue()
    {
        RecipesController controller = CreateController(
            mayEdit: true,
            [Scopes.BooksRead, Scopes.BooksWrite]
        );

        Results<Ok<RecipeJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetRecipeById(RecipeKey, UserKey, CancellationToken.None);

        Assert.True(Assert.IsType<Ok<RecipeJsonResponse>>(result.Result).Value!.MayEdit);
    }

    [Fact]
    public async Task GetRecipeById_BooksWriteScopeAndDomainDenied_ReturnsMayEditFalse()
    {
        RecipesController controller = CreateController(
            mayEdit: false,
            [Scopes.BooksRead, Scopes.BooksWrite]
        );

        Results<Ok<RecipeJsonResponse>, NotFound, ForbidHttpResult> result =
            await controller.GetRecipeById(RecipeKey, UserKey, CancellationToken.None);

        Assert.False(Assert.IsType<Ok<RecipeJsonResponse>>(result.Result).Value!.MayEdit);
    }

    [Fact]
    public async Task DeleteRecipeById_MissingBooksWriteScope_ReturnsForbid()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DefaultHttpContext context = CreateContext([Scopes.BooksRead]);
        RecipesController controller = new(recipesService, stringIdProvider)
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };

        Results<Ok, NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await controller.DeleteRecipeById(
                RecipeKey,
                new EtagValue("tag"),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        string[]? requiredScopes = context.RequiredScopesForChallenge();
        Assert.NotNull(requiredScopes);
        Assert.Equal([Scopes.BooksWrite], requiredScopes);
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteRecipeById_WithBooksWriteScope_ReturnsNoContent()
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider();
        IRecipesService recipesService = A.Fake<IRecipesService>();
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > deleteResult = new EmptySuccessResult();
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    RecipeId,
                    UserId,
                    "tag",
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(deleteResult));
        RecipesController controller = new(recipesService, stringIdProvider)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateContext([Scopes.BooksWrite]),
            },
        };

        Results<Ok, NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await controller.DeleteRecipeById(
                RecipeKey,
                new EtagValue("tag"),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NoContent>(result.Result);
        A.CallTo(() =>
                recipesService.QueueRecipeDeleteAsync(
                    RecipeId,
                    UserId,
                    "tag",
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    private static IStringIdProvider CreateStringIdProvider()
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong(RecipeKey)).Returns(RecipeId);
        A.CallTo(() => stringIdProvider.AsLong(UserKey)).Returns(UserId);
        A.CallTo(() => stringIdProvider.AsString(RecipeId)).Returns(RecipeKey);
        A.CallTo(() => stringIdProvider.AsString(BookId)).Returns("book-key");
        return stringIdProvider;
    }

    private static RecipesController CreateController(
        bool mayEdit,
        IReadOnlyCollection<string> scopes
    )
    {
        IStringIdProvider stringIdProvider = CreateStringIdProvider();

        IRecipesService recipesService = A.Fake<IRecipesService>();
        RecipeDao recipe = new()
        {
            Id = RecipeId,
            Name = "Tomato Soup",
            ShortDescription = "Warm and comforting",
            Details = "Simmer tomatoes.",
            BookId = BookId,
            Created = Instant.FromUtc(2025, 1, 1, 0, 0),
            LastModified = Instant.FromUtc(2025, 1, 2, 0, 0),
            ConcurrencyTag = "tag",
            MayEdit = mayEdit,
        };
        DatabaseResultVariant<SuccessResult<RecipeDao>, DatabaseNotFoundResult> getResult =
            new SuccessResult<RecipeDao>(recipe);
        A.CallTo(() => recipesService.GetRecipeAsync(RecipeId, UserId, A<CancellationToken>._))
            .Returns(Task.FromResult(getResult));

        return new RecipesController(recipesService, stringIdProvider)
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
