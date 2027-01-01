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
using Reciplex.Server.Database;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Host;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;
using ConflictResult = Reciplex.Server.Database.Results.ConflictResult;
using DatabaseNotFoundResult = Reciplex.Server.Database.Results.NotFoundResult;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class TrashControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";
    private const long UserId = 42;
    private const long BookId = 10;
    private const long RecipeId = 20;
    private const long AfterId = 5;
    private const long BeforeId = 30;
    private const string UserKey = "user-key";
    private const string BookKey = "book-key";
    private const string RecipeKey = "recipe-key";
    private const string AfterKey = "after-key";
    private const string BeforeKey = "before-key";
    private const string IfMatchTag = "tag";

    [Fact]
    public async Task GetTrashedBooks_MissingTrashReadScope_ReturnsForbidAndRecordsTrashRead()
    {
        Harness harness = CreateHarness([Scopes.BooksRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        > result = await harness.Controller.GetTrashedBooks(
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead);
        A.CallTo(() =>
                harness.RecipeBooksService.ListTrashedRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedBooks_ValidRequest_ReturnsMappedPage()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        Instant trashedTime = Instant.FromUtc(2025, 1, 2, 3, 4);
        Instant purgeAfter = Instant.FromUtc(2025, 2, 1, 3, 4);
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeBookDao>>,
            ValidationFailureResult
        > serviceResult = new SuccessResult<List<TrashedRecipeBookDao>>([
            new()
            {
                Book = new RecipeBookConciseDao
                {
                    Id = BookId,
                    Name = "Trashed Book",
                    ShortDescription = "Book description",
                },
                TrashedTime = trashedTime,
                PurgeAfter = purgeAfter,
                RecipeCount = 4,
                ConcurrencyTag = IfMatchTag,
            },
        ]);
        A.CallTo(() =>
                harness.RecipeBooksService.ListTrashedRecipeBooksAsync(
                    UserId,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        > result = await harness.Controller.GetTrashedBooks(
            UserKey,
            AfterKey,
            BeforeKey,
            "id-decreasing",
            CancellationToken.None,
            pageSize: 200
        );

        List<TrashedRecipeBookJsonResponse> books =
        [
            .. Assert.IsType<Ok<IEnumerable<TrashedRecipeBookJsonResponse>>>(result.Result).Value!,
        ];
        TrashedRecipeBookJsonResponse book = Assert.Single(books);
        Assert.Equal(BookKey, book.BookKey);
        Assert.Equal("Trashed Book", book.Name);
        Assert.Equal("Book description", book.ShortDescription);
        Assert.Equal(trashedTime, book.TrashedTime);
        Assert.Equal(purgeAfter, book.PurgeAfter);
        Assert.Equal(4, book.RecipeCount);
        Assert.Equal(IfMatchTag, book.ConcurrencyTag);
        A.CallTo(() =>
                harness.RecipeBooksService.ListTrashedRecipeBooksAsync(
                    UserId,
                    A<ListRecipeBooksArgs>.That.Matches(args =>
                        args.AfterBookKey == AfterId
                        && args.BeforeBookKey == BeforeId
                        && args.ResultOrder == RecordOrdering.ByIdDecreasing
                        && args.ResultCount == 100
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetTrashedBooks_InvalidAfterIdKey_ReturnsBadRequest()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        > result = await harness.Controller.GetTrashedBooks(
            UserKey,
            "bad-key",
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<BadRequest>(result.Result);
        A.CallTo(() =>
                harness.RecipeBooksService.ListTrashedRecipeBooksAsync(
                    A<long>._,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedBooks_InvalidResultOrdering_ReturnsBadRequest()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        > result = await harness.Controller.GetTrashedBooks(
            UserKey,
            null,
            null,
            "unknown",
            CancellationToken.None
        );

        Assert.IsType<BadRequest>(result.Result);
    }

    [Fact]
    public async Task GetTrashedBooks_ServiceValidationFailure_ReturnsBadRequest()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeBookDao>>,
            ValidationFailureResult
        > serviceResult = new ValidationFailureResult(
            new Dictionary<string, string[]> { { "AfterId", ["invalid"] } }
        );
        A.CallTo(() =>
                harness.RecipeBooksService.ListTrashedRecipeBooksAsync(
                    UserId,
                    A<ListRecipeBooksArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        > result = await harness.Controller.GetTrashedBooks(
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<BadRequest>(result.Result);
    }

    [Fact]
    public async Task GetTrashedBookRecipes_MissingTrashReadScope_ReturnsForbidAndRecordsTrashRead()
    {
        Harness harness = CreateHarness([Scopes.BooksRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedBookRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedBookRecipes(
            BookKey,
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead);
        A.CallTo(() =>
                harness.RecipesService.ListRecipesInTrashedBookAsync(
                    A<long>._,
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedBookRecipes_ValidRequest_ReturnsMappedPage()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        Instant purgeAfter = Instant.FromUtc(2025, 2, 1, 3, 4);
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            DatabaseNotFoundResult,
            ValidationFailureResult
        > serviceResult = new SuccessResult<List<TrashedRecipeDao>>([
            new()
            {
                Recipe = new RecipeListEntryDao
                {
                    Id = RecipeId,
                    Name = "Trashed Recipe",
                    ShortDescription = "Recipe description",
                    BookId = BookId,
                    ConcurrencyTag = IfMatchTag,
                },
                BookName = "Trashed Book",
                IndividuallyTrashed = true,
                TrashedTime = purgeAfter,
                PurgeAfter = purgeAfter,
            },
        ]);
        A.CallTo(() =>
                harness.RecipesService.ListRecipesInTrashedBookAsync(
                    UserId,
                    BookId,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedBookRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedBookRecipes(
            BookKey,
            UserKey,
            AfterKey,
            BeforeKey,
            "id-decreasing",
            CancellationToken.None,
            pageSize: 200
        );

        List<TrashedBookRecipeJsonResponse> recipes =
        [
            .. Assert.IsType<Ok<IEnumerable<TrashedBookRecipeJsonResponse>>>(result.Result).Value!,
        ];
        TrashedBookRecipeJsonResponse recipe = Assert.Single(recipes);
        Assert.Equal(RecipeKey, recipe.RecipeKey);
        Assert.Equal("Trashed Recipe", recipe.Name);
        Assert.Equal("Recipe description", recipe.ShortDescription);
        Assert.Equal(BookKey, recipe.BookKey);
        Assert.True(recipe.IndividuallyTrashed);
        Assert.Equal(purgeAfter, recipe.PurgeAfter);
        Assert.Equal(IfMatchTag, recipe.ConcurrencyTag);
        A.CallTo(() =>
                harness.RecipesService.ListRecipesInTrashedBookAsync(
                    UserId,
                    BookId,
                    A<ListRecipesArgs>.That.Matches(args =>
                        args.AfterRecipeId == AfterId
                        && args.BeforeRecipeId == BeforeId
                        && args.ResultOrder == RecordOrdering.ByIdDecreasing
                        && args.ResultCount == 100
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetTrashedBookRecipes_InvalidBookKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedBookRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedBookRecipes(
            "bad-key",
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.ListRecipesInTrashedBookAsync(
                    A<long>._,
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedBookRecipes_ServiceNotFound_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            DatabaseNotFoundResult,
            ValidationFailureResult
        > serviceResult = new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipesService.ListRecipesInTrashedBookAsync(
                    UserId,
                    BookId,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedBookRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedBookRecipes(
            BookKey,
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task GetTrashedRecipes_MissingTrashReadScope_ReturnsForbidAndRecordsTrashRead()
    {
        Harness harness = CreateHarness([Scopes.BooksRead]);

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedRecipes(
            UserKey,
            null,
            null,
            null,
            CancellationToken.None
        );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead);
        A.CallTo(() =>
                harness.RecipesService.ListTrashedRecipesAsync(
                    A<long>._,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedRecipes_ValidRequest_ReturnsMappedPage()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        Instant trashedTime = Instant.FromUtc(2025, 1, 2, 3, 4);
        Instant purgeAfter = Instant.FromUtc(2025, 2, 1, 3, 4);
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            ValidationFailureResult
        > serviceResult = new SuccessResult<List<TrashedRecipeDao>>([
            new()
            {
                Recipe = new RecipeListEntryDao
                {
                    Id = RecipeId,
                    Name = "Trashed Recipe",
                    ShortDescription = "Recipe description",
                    BookId = BookId,
                    ConcurrencyTag = IfMatchTag,
                },
                BookName = "Active Book",
                IndividuallyTrashed = true,
                TrashedTime = trashedTime,
                PurgeAfter = purgeAfter,
            },
        ]);
        A.CallTo(() =>
                harness.RecipesService.ListTrashedRecipesAsync(
                    UserId,
                    A<ListRecipesArgs>._,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeJsonResponse>>
        > result = await harness.Controller.GetTrashedRecipes(
            UserKey,
            AfterKey,
            BeforeKey,
            "id-decreasing",
            CancellationToken.None,
            pageSize: 200
        );

        List<TrashedRecipeJsonResponse> recipes =
        [
            .. Assert.IsType<Ok<IEnumerable<TrashedRecipeJsonResponse>>>(result.Result).Value!,
        ];
        TrashedRecipeJsonResponse recipe = Assert.Single(recipes);
        Assert.Equal(RecipeKey, recipe.RecipeKey);
        Assert.Equal("Trashed Recipe", recipe.Name);
        Assert.Equal("Recipe description", recipe.ShortDescription);
        Assert.Equal(BookKey, recipe.BookKey);
        Assert.Equal("Active Book", recipe.BookName);
        Assert.Equal(trashedTime, recipe.TrashedTime);
        Assert.Equal(purgeAfter, recipe.PurgeAfter);
        Assert.Equal(IfMatchTag, recipe.ConcurrencyTag);
        A.CallTo(() =>
                harness.RecipesService.ListTrashedRecipesAsync(
                    UserId,
                    A<ListRecipesArgs>.That.Matches(args =>
                        args.AfterRecipeId == AfterId
                        && args.BeforeRecipeId == BeforeId
                        && args.ResultOrder == RecordOrdering.ByIdDecreasing
                        && args.ResultCount == 100
                    ),
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetTrashedRecipe_MissingTrashReadScope_ReturnsForbidAndRecordsTrashRead()
    {
        Harness harness = CreateHarness([Scopes.BooksRead]);

        Results<NotFound, ForbidHttpResult, Ok<TrashedRecipeDetailJsonResponse>> result =
            await harness.Controller.GetTrashedRecipe(RecipeKey, UserKey, CancellationToken.None);

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead);
        A.CallTo(() =>
                harness.RecipesService.GetTrashedRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedRecipe_ValidRequest_ReturnsMappedFullDetails()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        Instant created = Instant.FromUtc(2025, 1, 1, 1, 2, 3);
        Instant lastModified = Instant.FromUtc(2025, 1, 2, 2, 3, 4);
        Instant trashedTime = Instant.FromUtc(2025, 1, 3, 3, 4, 5);
        Instant purgeAfter = Instant.FromUtc(2025, 2, 1, 3, 4);
        DatabaseResultVariant<
            SuccessResult<TrashedRecipeDetailDao>,
            DatabaseNotFoundResult
        > serviceResult = new SuccessResult<TrashedRecipeDetailDao>(
            new()
            {
                Recipe = new RecipeDao
                {
                    Id = RecipeId,
                    Name = "Trashed Recipe",
                    ShortDescription = "Recipe description",
                    Details = "# Trashed Recipe\n\nDetails",
                    BookId = BookId,
                    Created = created,
                    LastModified = lastModified,
                    ConcurrencyTag = IfMatchTag,
                    MayEdit = true,
                },
                BookName = "Trashed Book",
                BookTrashed = true,
                IndividuallyTrashed = false,
                TrashedTime = trashedTime,
                PurgeAfter = purgeAfter,
            }
        );
        A.CallTo(() =>
                harness.RecipesService.GetTrashedRecipeAsync(
                    UserId,
                    RecipeId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NotFound, ForbidHttpResult, Ok<TrashedRecipeDetailJsonResponse>> result =
            await harness.Controller.GetTrashedRecipe(RecipeKey, UserKey, CancellationToken.None);

        TrashedRecipeDetailJsonResponse recipe = Assert
            .IsType<Ok<TrashedRecipeDetailJsonResponse>>(result.Result)
            .Value!;
        Assert.Equal(RecipeKey, recipe.RecipeKey);
        Assert.Equal(BookKey, recipe.BookKey);
        Assert.Equal("Trashed Book", recipe.BookName);
        Assert.Equal("Trashed Recipe", recipe.Name);
        Assert.Equal("Recipe description", recipe.ShortDescription);
        Assert.Equal("# Trashed Recipe\n\nDetails", recipe.Details);
        Assert.True(recipe.BookTrashed);
        Assert.False(recipe.IndividuallyTrashed);
        Assert.Equal(created, recipe.Created);
        Assert.Equal(lastModified, recipe.LastModified);
        Assert.Equal(trashedTime, recipe.TrashedTime);
        Assert.Equal(purgeAfter, recipe.PurgeAfter);
        Assert.Equal(IfMatchTag, recipe.ConcurrencyTag);
    }

    [Fact]
    public async Task GetTrashedRecipe_InvalidRecipeKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<NotFound, ForbidHttpResult, Ok<TrashedRecipeDetailJsonResponse>> result =
            await harness.Controller.GetTrashedRecipe("bad-key", UserKey, CancellationToken.None);

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.GetTrashedRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task GetTrashedRecipe_ServiceNotFound_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);
        DatabaseResultVariant<
            SuccessResult<TrashedRecipeDetailDao>,
            DatabaseNotFoundResult
        > serviceResult = new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipesService.GetTrashedRecipeAsync(
                    UserId,
                    RecipeId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NotFound, ForbidHttpResult, Ok<TrashedRecipeDetailJsonResponse>> result =
            await harness.Controller.GetTrashedRecipe(RecipeKey, UserKey, CancellationToken.None);

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task RestoreTrashedBook_MissingTrashReadScope_ReturnsForbidAndRecordsAllRequiredScopes()
    {
        Harness harness = CreateHarness([Scopes.BooksWrite]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashRestore);
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RestoreTrashedBook_TrashReadOnly_ReturnsForbidRequiringTrashRestore()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashRestore);
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RestoreTrashedBook_WithRequiredScopes_ReturnsNoContent()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new EmptySuccessResult();
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NoContent>(result.Result);
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreTrashedBook_StaleIfMatch_ReturnsPreconditionFailed()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new ConflictResult();
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<PreconditionFailedHttpResult>(result.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreTrashedBook_DomainFailure_ReturnsNotFound(bool forbidden)
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = forbidden ? new ForbiddenResult() : new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task RestoreTrashedBook_InvalidBookKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedBook(
                "bad-key",
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipeBooksService.RestoreRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RestoreTrashedRecipe_TrashReadOnly_ReturnsForbidRequiringTrashRestore()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashRestore);
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RestoreTrashedRecipe_WithRequiredScopes_ReturnsNoContent()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new EmptySuccessResult();
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NoContent>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreTrashedRecipe_StaleIfMatch_ReturnsPreconditionFailed()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new ConflictResult();
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<PreconditionFailedHttpResult>(result.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreTrashedRecipe_DomainFailure_ReturnsNotFound(bool forbidden)
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = forbidden ? new ForbiddenResult() : new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task RestoreTrashedRecipe_InvalidRecipeKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashRestore]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.RestoreTrashedRecipe(
                "bad-key",
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.RestoreRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedBook_MissingTrashReadScope_ReturnsForbidAndRecordsAllRequiredScopes()
    {
        Harness harness = CreateHarness([Scopes.BooksWrite]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashPurge);
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedBook_TrashReadOnly_ReturnsForbidRequiringTrashPurge()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashPurge);
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedBook_WithRequiredScopes_ReturnsNoContent()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new EmptySuccessResult();
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NoContent>(result.Result);
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedBook_StaleIfMatch_ReturnsPreconditionFailed()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new ConflictResult();
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<PreconditionFailedHttpResult>(result.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentlyDeleteTrashedBook_DomainFailure_ReturnsNotFound(bool forbidden)
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = forbidden ? new ForbiddenResult() : new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    BookId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                BookKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedBook_InvalidBookKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedBook(
                "bad-key",
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipeBooksService.QueuePermanentlyDeleteRecipeBookAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedRecipe_MissingTrashReadScope_ReturnsForbidAndRecordsAllRequiredScopes()
    {
        Harness harness = CreateHarness([Scopes.BooksWrite]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashPurge);
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedRecipe_TrashReadOnly_ReturnsForbidRequiringTrashPurge()
    {
        Harness harness = CreateHarness([Scopes.TrashRead]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<ForbidHttpResult>(result.Result);
        AssertRequiredScopes(harness.Context, Scopes.TrashRead, Scopes.TrashPurge);
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedRecipe_WithRequiredScopes_ReturnsNoContent()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new EmptySuccessResult();
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NoContent>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedRecipe_StaleIfMatch_ReturnsPreconditionFailed()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = new ConflictResult();
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<PreconditionFailedHttpResult>(result.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentlyDeleteTrashedRecipe_DomainFailure_ReturnsNotFound(bool forbidden)
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);
        DatabaseResultVariant<
            EmptySuccessResult,
            DatabaseNotFoundResult,
            ForbiddenResult,
            ConflictResult
        > serviceResult = forbidden ? new ForbiddenResult() : new DatabaseNotFoundResult();
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    RecipeId,
                    UserId,
                    IfMatchTag,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(serviceResult));

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                RecipeKey,
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task PermanentlyDeleteTrashedRecipe_InvalidRecipeKey_ReturnsNotFound()
    {
        Harness harness = CreateHarness([Scopes.TrashRead, Scopes.TrashPurge]);

        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult> result =
            await harness.Controller.PermanentlyDeleteTrashedRecipe(
                "bad-key",
                new EtagValue(IfMatchTag),
                UserKey,
                CancellationToken.None
            );

        Assert.IsType<NotFound>(result.Result);
        A.CallTo(() =>
                harness.RecipesService.PermanentlyDeleteRecipeAsync(
                    A<long>._,
                    A<long>._,
                    A<string>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    private static void AssertRequiredScopes(
        DefaultHttpContext context,
        params string[] expectedScopes
    )
    {
        string[]? requiredScopes = context.RequiredScopesForChallenge();
        Assert.NotNull(requiredScopes);
        Assert.Equal(expectedScopes, requiredScopes);
    }

    private static Harness CreateHarness(IReadOnlyCollection<string> scopes)
    {
        IStringIdProvider stringIdProvider = A.Fake<IStringIdProvider>();
        A.CallTo(() => stringIdProvider.AsLong(UserKey)).Returns(UserId);
        A.CallTo(() => stringIdProvider.AsLong(BookKey)).Returns(BookId);
        A.CallTo(() => stringIdProvider.AsLong(RecipeKey)).Returns(RecipeId);
        A.CallTo(() => stringIdProvider.AsLong(AfterKey)).Returns(AfterId);
        A.CallTo(() => stringIdProvider.AsLong(BeforeKey)).Returns(BeforeId);
        A.CallTo(() => stringIdProvider.AsString(UserId)).Returns(UserKey);
        A.CallTo(() => stringIdProvider.AsString(BookId)).Returns(BookKey);
        A.CallTo(() => stringIdProvider.AsString(RecipeId)).Returns(RecipeKey);

        IRecipesService recipesService = A.Fake<IRecipesService>();
        IRecipeBooksService recipeBooksService = A.Fake<IRecipeBooksService>();
        DefaultHttpContext context = CreateContext(scopes);
        TrashController controller = new(recipesService, recipeBooksService, stringIdProvider)
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };

        return new Harness(controller, recipesService, recipeBooksService, context);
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

    private sealed class Harness(
        TrashController controller,
        IRecipesService recipesService,
        IRecipeBooksService recipeBooksService,
        DefaultHttpContext context
    )
    {
        public TrashController Controller { get; } = controller;

        public IRecipesService RecipesService { get; } = recipesService;

        public IRecipeBooksService RecipeBooksService { get; } = recipeBooksService;

        public DefaultHttpContext Context { get; } = context;
    }
}
