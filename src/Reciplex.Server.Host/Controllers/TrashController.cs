using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Antiforgery;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Host.Models;

namespace Reciplex.Server.Host.Controllers;

/// <summary>
/// Endpoints for working with trashed recipe books and recipes
/// </summary>
/// <param name="recipeService">Provides services for reading, restoring and purging recipes</param>
/// <param name="recipeBookService">Provides services for reading, restoring and purging recipe books</param>
/// <param name="stringIdProvider">service for marshalling ids to and from strings</param>
[ApiController]
[Route("trash")]
[Authorize]
public class TrashController(
    IRecipesService recipeService,
    IRecipeBooksService recipeBookService,
    IStringIdProvider stringIdProvider
) : ControllerBase
{
    /// <summary>
    /// Gets the user's trashed books
    /// <br />
    /// <pre><code>
    /// GET /trash/books?user={userKey}&amp;after-id={afterId}&amp;before-id={beforeId}&amp;result-ordering={id-increasing | id-decreasing}&amp;page-size={pageSize}
    /// </code></pre>
    /// </summary>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="afterIdString">Only include books after this key</param>
    /// <param name="beforeIdString">Only include books before this key</param>
    /// <param name="resultOrdering">The ordering of results</param>
    /// <param name="pageSize">Maximum number of books to return</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpGet("books")]
    public async Task<
        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedRecipeBookJsonResponse>>
        >
    > GetTrashedBooks(
        [FromQuery(Name = "user")] string userKey,
        [FromQuery(Name = "after-id")] string? afterIdString,
        [FromQuery(Name = "before-id")] string? beforeIdString,
        [FromQuery(Name = "result-ordering")] string? resultOrdering,
        CancellationToken cancellationToken,
        [FromQuery(Name = "page-size")] int pageSize = 50
    )
    {
        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        if (
            !TryParsePagingArgs(
                afterIdString,
                beforeIdString,
                resultOrdering,
                pageSize,
                out long? afterId,
                out long? beforeId,
                out Database.RecordOrdering parsedOrdering,
                out int resultCount
            )
        )
        {
            return TypedResults.BadRequest();
        }

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeBookDao>>,
            ValidationFailureResult
        > result = await recipeBookService.ListTrashedRecipeBooksAsync(
            userId,
            new ListRecipeBooksArgs()
            {
                AfterBookKey = afterId,
                BeforeBookKey = beforeId,
                ResultOrder = parsedOrdering,
                ResultCount = resultCount,
            },
            cancellationToken
        );

        return result.Result switch
        {
            ValidationFailureResult => TypedResults.BadRequest(),
            SuccessResult<List<TrashedRecipeBookDao>> successResult => TypedResults.Ok(
                successResult.Value.Select(ToJson)
            ),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Gets the recipes in a trashed book
    /// <br />
    /// <pre><code>
    /// GET /trash/books/{bookKey}/recipes?user={userKey}&amp;after-id={afterId}&amp;before-id={beforeId}&amp;result-ordering={id-increasing | id-decreasing}&amp;page-size={pageSize}
    /// </code></pre>
    /// </summary>
    /// <param name="bookKey">The key of the trashed book</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="afterIdString">Only include recipes after this key</param>
    /// <param name="beforeIdString">Only include recipes before this key</param>
    /// <param name="resultOrdering">The ordering of results</param>
    /// <param name="pageSize">Maximum number of recipes to return</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpGet("books/{bookKey}/recipes")]
    public async Task<
        Results<
            BadRequest,
            NotFound,
            ForbidHttpResult,
            Ok<IEnumerable<TrashedBookRecipeJsonResponse>>
        >
    > GetTrashedBookRecipes(
        [FromRoute] string bookKey,
        [FromQuery(Name = "user")] string userKey,
        [FromQuery(Name = "after-id")] string? afterIdString,
        [FromQuery(Name = "before-id")] string? beforeIdString,
        [FromQuery(Name = "result-ordering")] string? resultOrdering,
        CancellationToken cancellationToken,
        [FromQuery(Name = "page-size")] int pageSize = 50
    )
    {
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        if (
            !TryParsePagingArgs(
                afterIdString,
                beforeIdString,
                resultOrdering,
                pageSize,
                out long? afterId,
                out long? beforeId,
                out Database.RecordOrdering parsedOrdering,
                out int resultCount
            )
        )
        {
            return TypedResults.BadRequest();
        }

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            Database.Results.NotFoundResult,
            ValidationFailureResult
        > result = await recipeService.ListRecipesInTrashedBookAsync(
            userId,
            bookId,
            new ListRecipesArgs()
            {
                AfterRecipeId = afterId,
                BeforeRecipeId = beforeId,
                ResultOrder = parsedOrdering,
                ResultCount = resultCount,
            },
            cancellationToken
        );

        return result.Result switch
        {
            Database.Results.NotFoundResult => TypedResults.NotFound(),
            ValidationFailureResult => TypedResults.BadRequest(),
            SuccessResult<List<TrashedRecipeDao>> successResult => TypedResults.Ok(
                successResult.Value.Select(ToBookRecipeJson)
            ),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Gets the user's individually trashed recipes in active books
    /// <br />
    /// <pre><code>
    /// GET /trash/recipes?user={userKey}&amp;after-id={afterId}&amp;before-id={beforeId}&amp;result-ordering={id-increasing | id-decreasing}&amp;page-size={pageSize}
    /// </code></pre>
    /// </summary>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="afterIdString">Only include recipes after this key</param>
    /// <param name="beforeIdString">Only include recipes before this key</param>
    /// <param name="resultOrdering">The ordering of results</param>
    /// <param name="pageSize">Maximum number of recipes to return</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpGet("recipes")]
    public async Task<
        Results<BadRequest, NotFound, ForbidHttpResult, Ok<IEnumerable<TrashedRecipeJsonResponse>>>
    > GetTrashedRecipes(
        [FromQuery(Name = "user")] string userKey,
        [FromQuery(Name = "after-id")] string? afterIdString,
        [FromQuery(Name = "before-id")] string? beforeIdString,
        [FromQuery(Name = "result-ordering")] string? resultOrdering,
        CancellationToken cancellationToken,
        [FromQuery(Name = "page-size")] int pageSize = 50
    )
    {
        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        if (
            !TryParsePagingArgs(
                afterIdString,
                beforeIdString,
                resultOrdering,
                pageSize,
                out long? afterId,
                out long? beforeId,
                out Database.RecordOrdering parsedOrdering,
                out int resultCount
            )
        )
        {
            return TypedResults.BadRequest();
        }

        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            ValidationFailureResult
        > result = await recipeService.ListTrashedRecipesAsync(
            userId,
            new ListRecipesArgs()
            {
                AfterRecipeId = afterId,
                BeforeRecipeId = beforeId,
                ResultOrder = parsedOrdering,
                ResultCount = resultCount,
            },
            cancellationToken
        );

        return result.Result switch
        {
            ValidationFailureResult => TypedResults.BadRequest(),
            SuccessResult<List<TrashedRecipeDao>> successResult => TypedResults.Ok(
                successResult.Value.Select(ToJson)
            ),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Gets the full details of a trashed recipe
    /// <br />
    /// <pre><code>
    /// GET /trash/recipes/{recipeKey}?user={userKey}
    /// </code></pre>
    /// </summary>
    /// <param name="recipeKey">The key of the trashed recipe</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpGet("recipes/{recipeKey}")]
    public async Task<
        Results<NotFound, ForbidHttpResult, Ok<TrashedRecipeDetailJsonResponse>>
    > GetTrashedRecipe(
        [FromRoute] string recipeKey,
        [FromQuery(Name = "user")] string userKey,
        CancellationToken cancellationToken
    )
    {
        if (stringIdProvider.AsNonNegativeLong(recipeKey) is not long recipeId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        DatabaseResultVariant<
            SuccessResult<TrashedRecipeDetailDao>,
            Database.Results.NotFoundResult
        > result = await recipeService.GetTrashedRecipeAsync(userId, recipeId, cancellationToken);

        return result.Result switch
        {
            Database.Results.NotFoundResult => TypedResults.NotFound(),
            SuccessResult<TrashedRecipeDetailDao> successResult => TypedResults.Ok(
                ToJson(successResult.Value)
            ),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Restores a trashed recipe book
    /// <br />
    /// <pre><code>
    /// POST /trash/books/{bookKey}/restore?user={userKey}
    /// If-Match: {ifMatch}
    /// </code></pre>
    /// </summary>
    /// <param name="bookKey">The key of the trashed book</param>
    /// <param name="ifMatch">The recipe book etag</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpPost("books/{bookKey}/restore")]
    [ValidateAntiforgeryTokenUnlessJwt]
    public async Task<
        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult>
    > RestoreTrashedBook(
        [FromRoute] string bookKey,
        [BindRequired] [FromHeader(Name = "If-Match")] EtagValue ifMatch,
        [FromQuery(Name = "user")] string userKey,
        CancellationToken cancellationToken
    )
    {
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead, Scopes.TrashRestore],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        DatabaseResultVariant<
            EmptySuccessResult,
            Database.Results.NotFoundResult,
            ForbiddenResult,
            Database.Results.ConflictResult
        > result = await recipeBookService.RestoreRecipeBookAsync(
            bookId,
            userId,
            ifMatch.Value,
            cancellationToken
        );

        return result.Result switch
        {
            EmptySuccessResult => TypedResults.NoContent(),
            Database.Results.NotFoundResult or ForbiddenResult => TypedResults.NotFound(),
            Database.Results.ConflictResult => new PreconditionFailedHttpResult("If-Match"),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Restores an individually trashed recipe
    /// <br />
    /// <pre><code>
    /// POST /trash/recipes/{recipeKey}/restore?user={userKey}
    /// If-Match: {ifMatch}
    /// </code></pre>
    /// </summary>
    /// <param name="recipeKey">The key of the trashed recipe</param>
    /// <param name="ifMatch">The recipe etag</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpPost("recipes/{recipeKey}/restore")]
    [ValidateAntiforgeryTokenUnlessJwt]
    public async Task<
        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult>
    > RestoreTrashedRecipe(
        [FromRoute] string recipeKey,
        [BindRequired] [FromHeader(Name = "If-Match")] EtagValue ifMatch,
        [FromQuery(Name = "user")] string userKey,
        CancellationToken cancellationToken
    )
    {
        if (stringIdProvider.AsNonNegativeLong(recipeKey) is not long recipeId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead, Scopes.TrashRestore],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        DatabaseResultVariant<
            EmptySuccessResult,
            Database.Results.NotFoundResult,
            ForbiddenResult,
            Database.Results.ConflictResult
        > result = await recipeService.RestoreRecipeAsync(
            recipeId,
            userId,
            ifMatch.Value,
            cancellationToken
        );

        return result.Result switch
        {
            EmptySuccessResult => TypedResults.NoContent(),
            Database.Results.NotFoundResult or ForbiddenResult => TypedResults.NotFound(),
            Database.Results.ConflictResult => new PreconditionFailedHttpResult("If-Match"),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Permanently deletes a trashed recipe book
    /// <br />
    /// <pre><code>
    /// DELETE /trash/books/{bookKey}?user={userKey}
    /// If-Match: {ifMatch}
    /// </code></pre>
    /// </summary>
    /// <param name="bookKey">The key of the trashed book</param>
    /// <param name="ifMatch">The recipe book etag</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpDelete("books/{bookKey}")]
    [ValidateAntiforgeryTokenUnlessJwt]
    public async Task<
        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult>
    > PermanentlyDeleteTrashedBook(
        [FromRoute] string bookKey,
        [BindRequired] [FromHeader(Name = "If-Match")] EtagValue ifMatch,
        [FromQuery(Name = "user")] string userKey,
        CancellationToken cancellationToken
    )
    {
        if (stringIdProvider.AsNonNegativeLong(bookKey) is not long bookId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead, Scopes.TrashPurge],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        DatabaseResultVariant<
            EmptySuccessResult,
            Database.Results.NotFoundResult,
            ForbiddenResult,
            Database.Results.ConflictResult
        > result = await recipeBookService.QueuePermanentlyDeleteRecipeBookAsync(
            bookId,
            userId,
            ifMatch.Value,
            cancellationToken
        );

        return result.Result switch
        {
            EmptySuccessResult => TypedResults.NoContent(),
            Database.Results.NotFoundResult or ForbiddenResult => TypedResults.NotFound(),
            Database.Results.ConflictResult => new PreconditionFailedHttpResult("If-Match"),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Permanently deletes a trashed recipe
    /// <br />
    /// <pre><code>
    /// DELETE /trash/recipes/{recipeKey}?user={userKey}
    /// If-Match: {ifMatch}
    /// </code></pre>
    /// </summary>
    /// <param name="recipeKey">The key of the trashed recipe</param>
    /// <param name="ifMatch">The recipe etag</param>
    /// <param name="userKey">Key of the user performing the action</param>
    /// <param name="cancellationToken">token that cancels when the connection is closed</param>
    /// <returns>Task that resolves to the HTTP response</returns>
    [HttpDelete("recipes/{recipeKey}")]
    [ValidateAntiforgeryTokenUnlessJwt]
    public async Task<
        Results<NoContent, NotFound, PreconditionFailedHttpResult, ForbidHttpResult>
    > PermanentlyDeleteTrashedRecipe(
        [FromRoute] string recipeKey,
        [BindRequired] [FromHeader(Name = "If-Match")] EtagValue ifMatch,
        [FromQuery(Name = "user")] string userKey,
        CancellationToken cancellationToken
    )
    {
        if (stringIdProvider.AsNonNegativeLong(recipeKey) is not long recipeId)
        {
            return TypedResults.NotFound();
        }

        UserAccessResult userAccess = await HttpContext.CheckUserAccessAsync(
            stringIdProvider,
            userKey,
            [Scopes.TrashRead, Scopes.TrashPurge],
            cancellationToken
        );
        if (userAccess.Access == RequestAccessResult.MissingScope)
        {
            return TypedResults.Forbid();
        }
        if (userAccess.Access != RequestAccessResult.Allowed)
        {
            return TypedResults.NotFound();
        }
        long userId = userAccess.UserId;

        DatabaseResultVariant<
            EmptySuccessResult,
            Database.Results.NotFoundResult,
            ForbiddenResult,
            Database.Results.ConflictResult
        > result = await recipeService.PermanentlyDeleteRecipeAsync(
            recipeId,
            userId,
            ifMatch.Value,
            cancellationToken
        );

        return result.Result switch
        {
            EmptySuccessResult => TypedResults.NoContent(),
            Database.Results.NotFoundResult or ForbiddenResult => TypedResults.NotFound(),
            Database.Results.ConflictResult => new PreconditionFailedHttpResult("If-Match"),
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>
    /// Parses the paging arguments shared by the trash listing endpoints
    /// </summary>
    /// <param name="afterIdString">Only include items after this key</param>
    /// <param name="beforeIdString">Only include items before this key</param>
    /// <param name="resultOrdering">The ordering of results (<c>id-increasing</c> or <c>id-decreasing</c>)</param>
    /// <param name="pageSize">Requested number of results, clamped to 1..100</param>
    /// <param name="afterId">The parsed after id, or null when not supplied</param>
    /// <param name="beforeId">The parsed before id, or null when not supplied</param>
    /// <param name="recordOrdering">The parsed result ordering</param>
    /// <param name="resultCount">The clamped number of results to return</param>
    /// <returns><c>true</c> when all arguments are valid; otherwise <c>false</c></returns>
    private bool TryParsePagingArgs(
        string? afterIdString,
        string? beforeIdString,
        string? resultOrdering,
        int pageSize,
        out long? afterId,
        out long? beforeId,
        out Database.RecordOrdering recordOrdering,
        out int resultCount
    )
    {
        afterId = null;
        beforeId = null;
        recordOrdering = Database.RecordOrdering.ByIdIncreasing;
        resultCount = Math.Min(100, Math.Max(1, pageSize));

        if (!string.IsNullOrWhiteSpace(afterIdString))
        {
            afterId = stringIdProvider.AsNonNegativeLong(afterIdString);
            if (afterId is null)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(beforeIdString))
        {
            beforeId = stringIdProvider.AsNonNegativeLong(beforeIdString);
            if (beforeId is null)
            {
                return false;
            }
        }

        const string OrderIdIncreasing = "id-increasing";
        const string OrderIdDecreasing = "id-decreasing";

        Database.RecordOrdering? parsedOrdering = resultOrdering switch
        {
            OrderIdDecreasing => Database.RecordOrdering.ByIdDecreasing,
            null or OrderIdIncreasing => Database.RecordOrdering.ByIdIncreasing,
            _ => null,
        };

        if (parsedOrdering is null)
        {
            return false;
        }

        recordOrdering = parsedOrdering.Value;
        return true;
    }

    /// <summary>
    /// Creates a trash book json model from a <see cref="TrashedRecipeBookDao"/>
    /// </summary>
    /// <param name="book">the source book data used to populate this model</param>
    private TrashedRecipeBookJsonResponse ToJson(TrashedRecipeBookDao book)
    {
        return new TrashedRecipeBookJsonResponse()
        {
            BookKey = stringIdProvider.AsString(book.Book.Id),
            Name = book.Book.Name,
            ShortDescription = book.Book.ShortDescription,
            TrashedTime = book.TrashedTime,
            PurgeAfter = book.PurgeAfter,
            RecipeCount = book.RecipeCount,
            ConcurrencyTag = book.ConcurrencyTag,
        };
    }

    /// <summary>
    /// Creates a trash book recipe json model from a <see cref="TrashedRecipeDao"/>
    /// </summary>
    /// <param name="recipe">the source recipe data used to populate this model</param>
    private TrashedBookRecipeJsonResponse ToBookRecipeJson(TrashedRecipeDao recipe)
    {
        return new TrashedBookRecipeJsonResponse()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            IndividuallyTrashed = recipe.IndividuallyTrashed,
            PurgeAfter = recipe.PurgeAfter,
            ConcurrencyTag = recipe.Recipe.ConcurrencyTag,
        };
    }

    /// <summary>
    /// Creates a trash recipe details json model from a <see cref="TrashedRecipeDetailDao"/>
    /// </summary>
    /// <param name="recipe">the source recipe data used to populate this model</param>
    private TrashedRecipeDetailJsonResponse ToJson(TrashedRecipeDetailDao recipe)
    {
        return new TrashedRecipeDetailJsonResponse()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            BookName = recipe.BookName,
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            Details = recipe.Recipe.Details,
            BookTrashed = recipe.BookTrashed,
            IndividuallyTrashed = recipe.IndividuallyTrashed,
            Created = recipe.Recipe.Created,
            LastModified = recipe.Recipe.LastModified,
            TrashedTime = recipe.TrashedTime,
            PurgeAfter = recipe.PurgeAfter,
            ConcurrencyTag = recipe.Recipe.ConcurrencyTag,
        };
    }

    /// <summary>
    /// Creates a trash recipe json model from a <see cref="TrashedRecipeDao"/>
    /// </summary>
    /// <param name="recipe">the source recipe data used to populate this model</param>
    private TrashedRecipeJsonResponse ToJson(TrashedRecipeDao recipe)
    {
        return new TrashedRecipeJsonResponse()
        {
            RecipeKey = stringIdProvider.AsString(recipe.Recipe.Id),
            Name = recipe.Recipe.Name,
            ShortDescription = recipe.Recipe.ShortDescription,
            BookKey = stringIdProvider.AsString(recipe.Recipe.BookId),
            BookName = recipe.BookName,
            TrashedTime = recipe.TrashedTime,
            PurgeAfter = recipe.PurgeAfter,
            ConcurrencyTag = recipe.Recipe.ConcurrencyTag,
        };
    }
}
