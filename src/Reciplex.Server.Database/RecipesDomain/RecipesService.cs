using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using NodaTime;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Reciplex.Server.Database.RecipesDomain;

/// <summary>
/// Implements <see cref="IRecipeService"/>
/// </summary>
/// <param name="dbFactory">database connection factory</param>
/// <param name="clock">time provider</param>
/// <param name="concurrencyTagProvider">concurrency token provider</param>
/// <param name="recipeSearchExportStatusRepository">repository for tracking recipe search export status</param>
/// <param name="options">trash options</param>
internal sealed class RecipesService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IClock clock,
    IConcurrencyTagProvider concurrencyTagProvider,
    IRecipeSearchExportStatusRepository recipeSearchExportStatusRepository,
    IOptions<TrashOptions> options
) : IRecipesService
{
    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult
        >
    > CreateRecipeAsync(long bookId, long userId, CreateRecipeArgs args, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        CreateRecipeArgsValidator validator = new();
        ValidationResult validationResult = await validator.ValidateAsync(args, ct);
        if (!validationResult.IsValid)
        {
            return new ValidationFailureResult(validationResult.ToDictionary());
        }

        BookWithMaterializedPermissions? bookLookup =
            await dbContext.GetBookWithUserPermissionsAsync(bookId, userId, ct);

        if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
        {
            return new NotFoundResult();
        }

        if (!bookLookup.PermissionFlags.MayEditBook)
        {
            return new ForbiddenResult();
        }

        long now = clock.NowUtcUnixSeconds();

        RecipeDbObject recipeDbObject = new()
        {
            RecipeBookFk = bookLookup.Book.Id,
            Name = args.Name,
            ShortDescription = args.ShortDescription,
            Details = args.Details,
            Created = now,
            LastModified = now,
            ConcurrencyTag = concurrencyTagProvider.NextTag(),
        };
        dbContext.Add(recipeDbObject);

        var searchStatus = new SearchExtractionStatusDbObject
        {
            Recipe = recipeDbObject,
            RecipeBookFk = bookLookup.Book.Id,
            RowKind = SearchExportRowKind.Recipe,
        };
        dbContext.Add(searchStatus);

        await dbContext.SaveChangesAsync(ct);

        recipeSearchExportStatusRepository.SignalExtractionWork();
        return new SuccessResult<RecipeDao>(DbObjectToRecipeDao(recipeDbObject, true));
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > QueueRecipeDeleteAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        RecipeDbObject? recipe = await dbContext
            .Recipes.WithRecipeId(recipeId)
            .NotTrashed()
            .FirstOrDefaultAsync(ct);

        if (recipe is null)
        {
            return new NotFoundResult();
        }

        BookWithMaterializedPermissions? bookLookup =
            await dbContext.GetBookWithUserPermissionsAsync(recipe.RecipeBookFk, userId, ct);

        if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
        {
            return new NotFoundResult();
        }

        if (!bookLookup.PermissionFlags.MayEditBook)
        {
            return new ForbiddenResult();
        }

        if (recipe.ConcurrencyTag != concurrencyTag)
        {
            return new ConflictResult(recipe.ConcurrencyTag);
        }

        long now = clock.NowUtcUnixSeconds();
        recipe.LastModified = now;
        recipe.UserTrashedTime = now;
        recipe.UserPurgeAfter = now + (long)options.Value.Retention.TotalSeconds;
        recipe.IsTrashed = true;
        recipe.ConcurrencyTag = concurrencyTagProvider.NextTag();

        try
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);
            await dbContext
                .SearchExtractionTrackers.Where(row =>
                    row.RecipeBookFk == recipe.RecipeBookFk
                    && row.RowKind == SearchExportRowKind.Recipe
                    && row.RecipeFk == recipe.Id
                )
                .QueuePendingDeleteAsync(includeDeleted: false, ct);

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ConflictResult();
        }
        recipeSearchExportStatusRepository.SignalDeletionWork();
        return new EmptySuccessResult();
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > RestoreRecipeAsync(long recipeId, long userId, string concurrencyTag, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        RecipeDbObject? recipe = await dbContext
            .Recipes.WithRecipeId(recipeId)
            .FirstOrDefaultAsync(ct);

        if (recipe is null || !recipe.IsTrashed || recipe.UserTrashedTime == null)
        {
            return new NotFoundResult();
        }

        RecipeBookDbObject? book = await dbContext
            .RecipeBooks.WithBookId(recipe.RecipeBookFk)
            .FirstOrDefaultAsync(ct);
        if (book is null)
        {
            return new NotFoundResult();
        }

        bool bookTrashed = book.TrashedTime != null;
        if (bookTrashed)
        {
            if (book.OwnerFk != userId)
            {
                return new NotFoundResult();
            }
        }
        else
        {
            BookWithMaterializedPermissions? bookLookup =
                await dbContext.GetBookWithUserPermissionsAsync(recipe.RecipeBookFk, userId, ct);

            if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
            {
                return new NotFoundResult();
            }

            if (!bookLookup.PermissionFlags.MayEditBook)
            {
                return new ForbiddenResult();
            }
        }

        if (recipe.ConcurrencyTag != concurrencyTag)
        {
            return new ConflictResult(recipe.ConcurrencyTag);
        }

        long now = clock.NowUtcUnixSeconds();
        recipe.UserTrashedTime = null;
        recipe.UserPurgeAfter = null;
        recipe.IsTrashed = recipe.BookTrashedTime != null;
        recipe.LastModified = now;
        recipe.ConcurrencyTag = concurrencyTagProvider.NextTag();

        try
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);
            if (!bookTrashed)
            {
                await dbContext
                    .SearchExtractionTrackers.Where(row =>
                        row.RecipeBookFk == recipe.RecipeBookFk
                        && row.RowKind == SearchExportRowKind.Recipe
                        && row.RecipeFk == recipe.Id
                    )
                    .RestorePendingExtractionAsync(onlyDeletionStatuses: true, ct);
            }

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ConflictResult();
        }

        if (!bookTrashed)
        {
            recipeSearchExportStatusRepository.SignalExtractionWork();
        }
        return new EmptySuccessResult();
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<EmptySuccessResult, NotFoundResult, ForbiddenResult, ConflictResult>
    > PermanentlyDeleteRecipeAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        RecipeDbObject? recipe = await dbContext
            .Recipes.WithRecipeId(recipeId)
            .FirstOrDefaultAsync(ct);

        if (recipe is null || !recipe.IsTrashed)
        {
            return new NotFoundResult();
        }

        RecipeBookDbObject? book = await dbContext
            .RecipeBooks.WithBookId(recipe.RecipeBookFk)
            .FirstOrDefaultAsync(ct);
        if (book is null)
        {
            return new NotFoundResult();
        }

        if (book.TrashedTime != null)
        {
            if (book.OwnerFk != userId)
            {
                return new NotFoundResult();
            }
        }
        else
        {
            BookWithMaterializedPermissions? bookLookup =
                await dbContext.GetBookWithUserPermissionsAsync(recipe.RecipeBookFk, userId, ct);

            if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
            {
                return new NotFoundResult();
            }

            if (!bookLookup.PermissionFlags.OwnsBook)
            {
                return new ForbiddenResult();
            }
        }

        if (recipe.ConcurrencyTag != concurrencyTag)
        {
            return new ConflictResult(recipe.ConcurrencyTag);
        }

        long now = clock.NowUtcUnixSeconds();
        recipe.UserTrashedTime ??= now;
        recipe.UserPurgeAfter = now;
        recipe.IsTrashed = true;
        recipe.LastModified = now;
        recipe.ConcurrencyTag = concurrencyTagProvider.NextTag();

        try
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);
            await dbContext
                .SearchExtractionTrackers.Where(row =>
                    row.RecipeBookFk == recipe.RecipeBookFk
                    && row.RowKind == SearchExportRowKind.Recipe
                    && row.RecipeFk == recipe.Id
                )
                .QueuePendingDeleteAsync(includeDeleted: false, ct);

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ConflictResult();
        }

        recipeSearchExportStatusRepository.SignalDeletionWork();
        return new EmptySuccessResult();
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<SuccessResult<RecipeDao>, NotFoundResult>
    > GetRecipeAsync(long recipeId, long userId, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        RecipeDbObject? recipe = await dbContext
            .Recipes.AsNoTracking()
            .WithRecipeId(recipeId)
            .NotTrashed()
            .FirstOrDefaultAsync(ct);

        if (recipe is null)
        {
            return new NotFoundResult();
        }

        BookWithMaterializedPermissions? bookLookup =
            await dbContext.GetBookWithUserPermissionsAsync(recipe.RecipeBookFk, userId, ct);

        if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
        {
            return new NotFoundResult();
        }

        return new SuccessResult<RecipeDao>(
            DbObjectToRecipeDao(recipe, bookLookup.PermissionFlags.MayEditBook)
        );
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<SuccessResult<List<RecipeListEntryDao>>, NotFoundResult>
    > ListRecipesAsync(long userId, ListRecipesArgs args, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        IQueryable<RecipeDbObject> query;
        if (args.RecipeBookId is long bookId)
        {
            BookWithMaterializedPermissions? bookData =
                await dbContext.GetBookWithUserPermissionsAsync(bookId, userId, ct);

            if (bookData is null)
            {
                return new NotFoundResult();
            }

            if (!bookData.PermissionFlags.MayViewBook)
            {
                return new NotFoundResult();
            }

            query = dbContext.Recipes.AsNoTracking().NotTrashed().ScopeToBook(bookId);
        }
        else
        {
            query = dbContext
                .RecipeBooks.AsNoTracking()
                .NotTrashed()
                .UserHasAccess(userId)
                .SelectMany(b => b.Recipes)
                .NotTrashed();
        }

        if (args.AfterRecipeId is long afterRecipeId)
        {
            query = query.Where(r => r.Id > afterRecipeId);
        }

        if (args.BeforeRecipeId is long beforeRecipeId)
        {
            query = query.Where(r => r.Id < beforeRecipeId);
        }

        RecordOrdering? ordering = args.ResultOrder;
        if (ordering == RecordOrdering.ByIdDecreasing)
        {
            query = query.OrderByDescending(r => r.Id);
        }
        else
        {
            query = query.OrderBy(r => r.Id);
        }

        return new SuccessResult<List<RecipeListEntryDao>>(
            await query
                .Select(r => new RecipeListEntryDao()
                {
                    Id = r.Id,
                    Name = r.Name,
                    ShortDescription = r.ShortDescription,
                    BookId = r.RecipeBookFk,
                    ConcurrencyTag = r.ConcurrencyTag,
                })
                .Take(args.ResultCount)
                .ToListAsync(ct)
        );
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<SuccessResult<List<TrashedRecipeDao>>, ValidationFailureResult>
    > ListTrashedRecipesAsync(long userId, ListRecipesArgs args, CancellationToken ct)
    {
        if (args.AfterRecipeId is < 0)
        {
            return MakeValidationError(
                "AfterRecipeId",
                $"Value '{args.AfterRecipeId}' is not a valid record id"
            );
        }

        if (args.BeforeRecipeId is < 0)
        {
            return MakeValidationError(
                "BeforeRecipeId",
                $"Value '{args.BeforeRecipeId}' is not a valid record id"
            );
        }

        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        IQueryable<RecipeDbObject> query = dbContext
            .Recipes.AsNoTracking()
            .Where(recipe =>
                recipe.UserTrashedTime != null
                && recipe.RecipeBook!.TrashedTime == null
                && (
                    recipe.RecipeBook.OwnerFk == userId
                    || recipe.RecipeBook.AdditionalUsers.Any(access =>
                        access.UserFk == userId
                        && access.Reviewed
                        && access.MayViewBook
                        && access.MayEditBook
                    )
                )
            );

        if (args.AfterRecipeId is long afterRecipeId)
        {
            query = query.Where(recipe => recipe.Id > afterRecipeId);
        }

        if (args.BeforeRecipeId is long beforeRecipeId)
        {
            query = query.Where(recipe => recipe.Id < beforeRecipeId);
        }

        query =
            args.ResultOrder == RecordOrdering.ByIdDecreasing
                ? query.OrderByDescending(recipe => recipe.Id)
                : query.OrderBy(recipe => recipe.Id);

        var rows = await query
            .Take(args.ResultCount)
            .Select(recipe => new
            {
                recipe.Id,
                recipe.Name,
                recipe.ShortDescription,
                BookId = recipe.RecipeBookFk,
                BookName = recipe.RecipeBook!.Name,
                recipe.UserTrashedTime,
                recipe.UserPurgeAfter,
                recipe.ConcurrencyTag,
            })
            .ToListAsync(ct);

        return new SuccessResult<List<TrashedRecipeDao>>([
            .. rows.Select(row => new TrashedRecipeDao
            {
                Recipe = new RecipeListEntryDao
                {
                    Id = row.Id,
                    Name = row.Name,
                    ShortDescription = row.ShortDescription,
                    BookId = row.BookId,
                    ConcurrencyTag = row.ConcurrencyTag,
                },
                BookName = row.BookName,
                IndividuallyTrashed = true,
                TrashedTime = Instant.FromUnixTimeSeconds(row.UserTrashedTime!.Value),
                PurgeAfter = Instant.FromUnixTimeSeconds(row.UserPurgeAfter!.Value),
            }),
        ]);
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<
            SuccessResult<List<TrashedRecipeDao>>,
            NotFoundResult,
            ValidationFailureResult
        >
    > ListRecipesInTrashedBookAsync(
        long userId,
        long bookId,
        ListRecipesArgs args,
        CancellationToken ct
    )
    {
        if (args.AfterRecipeId is < 0)
        {
            return MakeValidationError(
                "AfterRecipeId",
                $"Value '{args.AfterRecipeId}' is not a valid record id"
            );
        }

        if (args.BeforeRecipeId is < 0)
        {
            return MakeValidationError(
                "BeforeRecipeId",
                $"Value '{args.BeforeRecipeId}' is not a valid record id"
            );
        }

        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        var book = await dbContext
            .RecipeBooks.AsNoTracking()
            .Where(book => book.Id == bookId && book.OwnerFk == userId && book.TrashedTime != null)
            .Select(book => new
            {
                book.Id,
                book.Name,
                book.TrashedTime,
                book.PurgeAfter,
            })
            .FirstOrDefaultAsync(ct);

        if (book is null)
        {
            return new NotFoundResult();
        }

        long bookPurgeAfter = book.PurgeAfter ?? book.TrashedTime!.Value;
        IQueryable<RecipeDbObject> query = dbContext
            .Recipes.AsNoTracking()
            .Where(recipe => recipe.RecipeBookFk == bookId);

        if (args.AfterRecipeId is long afterRecipeId)
        {
            query = query.Where(recipe => recipe.Id > afterRecipeId);
        }

        if (args.BeforeRecipeId is long beforeRecipeId)
        {
            query = query.Where(recipe => recipe.Id < beforeRecipeId);
        }

        query =
            args.ResultOrder == RecordOrdering.ByIdDecreasing
                ? query.OrderByDescending(recipe => recipe.Id)
                : query.OrderBy(recipe => recipe.Id);

        var rows = await query
            .Take(args.ResultCount)
            .Select(recipe => new
            {
                recipe.Id,
                recipe.Name,
                recipe.ShortDescription,
                BookId = recipe.RecipeBookFk,
                IndividuallyTrashed = recipe.UserTrashedTime != null,
                recipe.UserTrashedTime,
                recipe.UserPurgeAfter,
                recipe.ConcurrencyTag,
            })
            .ToListAsync(ct);

        return new SuccessResult<List<TrashedRecipeDao>>([
            .. rows.Select(row => new TrashedRecipeDao
            {
                Recipe = new RecipeListEntryDao
                {
                    Id = row.Id,
                    Name = row.Name,
                    ShortDescription = row.ShortDescription,
                    BookId = row.BookId,
                    ConcurrencyTag = row.ConcurrencyTag,
                },
                BookName = book.Name,
                IndividuallyTrashed = row.IndividuallyTrashed,
                TrashedTime = Instant.FromUnixTimeSeconds(
                    row.UserTrashedTime ?? book.TrashedTime!.Value
                ),
                PurgeAfter = Instant.FromUnixTimeSeconds(row.UserPurgeAfter ?? bookPurgeAfter),
            }),
        ]);
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<SuccessResult<TrashedRecipeDetailDao>, NotFoundResult>
    > GetTrashedRecipeAsync(long userId, long recipeId, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        var row = await dbContext
            .Recipes.AsNoTracking()
            .Where(recipe => recipe.Id == recipeId && recipe.IsTrashed)
            .Select(recipe => new
            {
                recipe.Id,
                recipe.Name,
                recipe.ShortDescription,
                recipe.Details,
                recipe.Created,
                recipe.LastModified,
                recipe.ConcurrencyTag,
                recipe.UserTrashedTime,
                recipe.UserPurgeAfter,
                RecipeBookTrashedTime = recipe.BookTrashedTime,
                BookId = recipe.RecipeBookFk,
                BookName = recipe.RecipeBook!.Name,
                BookTrashedTime = recipe.RecipeBook.TrashedTime,
                BookPurgeAfter = recipe.RecipeBook.PurgeAfter,
                BookOwnerFk = recipe.RecipeBook.OwnerFk,
            })
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            return new NotFoundResult();
        }

        bool bookTrashed = row.BookTrashedTime != null;
        if (bookTrashed)
        {
            if (row.BookOwnerFk != userId)
            {
                return new NotFoundResult();
            }
        }
        else
        {
            if (row.UserTrashedTime is null)
            {
                return new NotFoundResult();
            }

            if (row.BookOwnerFk != userId)
            {
                bool hasEditAccess = await dbContext.RecipeBookAccessEntries.AnyAsync(
                    access =>
                        access.RecipeBookFk == row.BookId
                        && access.UserFk == userId
                        && access.Reviewed
                        && access.MayViewBook
                        && access.MayEditBook,
                    ct
                );
                if (!hasEditAccess)
                {
                    return new NotFoundResult();
                }
            }
        }

        long trashedTime =
            row.UserTrashedTime ?? row.RecipeBookTrashedTime ?? row.BookTrashedTime ?? row.Created;
        long purgeAfter = row.UserPurgeAfter ?? row.BookPurgeAfter ?? trashedTime;

        return new SuccessResult<TrashedRecipeDetailDao>(
            new TrashedRecipeDetailDao
            {
                Recipe = new RecipeDao
                {
                    Id = row.Id,
                    Name = row.Name,
                    ShortDescription = row.ShortDescription,
                    ConcurrencyTag = row.ConcurrencyTag,
                    LastModified = Instant.FromUnixTimeSeconds(row.LastModified),
                    Created = Instant.FromUnixTimeSeconds(row.Created),
                    BookId = row.BookId,
                    Details = row.Details,
                    MayEdit = true,
                },
                BookName = row.BookName,
                BookTrashed = bookTrashed,
                IndividuallyTrashed = row.UserTrashedTime != null,
                TrashedTime = Instant.FromUnixTimeSeconds(trashedTime),
                PurgeAfter = Instant.FromUnixTimeSeconds(purgeAfter),
            }
        );
    }

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<
            SuccessResult<RecipeDao>,
            ForbiddenResult,
            NotFoundResult,
            ValidationFailureResult,
            ConflictResult
        >
    > UpdateRecipeAsync(
        long recipeId,
        long userId,
        string concurrencyTag,
        UpdateRecipeArgs args,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);

        UpdateRecipeArgsValidator validator = new();
        ValidationResult validationResult = await validator.ValidateAsync(args, ct);
        if (!validationResult.IsValid)
        {
            return new ValidationFailureResult(validationResult.ToDictionary());
        }

        RecipeDbObject? recipe = await dbContext
            .Recipes.WithRecipeId(recipeId)
            .NotTrashed()
            .FirstOrDefaultAsync(ct);

        if (recipe is null)
        {
            return new NotFoundResult();
        }

        BookWithMaterializedPermissions? bookLookup =
            await dbContext.GetBookWithUserPermissionsAsync(recipe.RecipeBookFk, userId, ct);

        if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
        {
            return new NotFoundResult();
        }
        if (!bookLookup.PermissionFlags.MayEditBook)
        {
            return new ForbiddenResult();
        }

        if (recipe.ConcurrencyTag != concurrencyTag)
        {
            return new ConflictResult(recipe.ConcurrencyTag);
        }

        recipe.Name = args.Name;
        recipe.ShortDescription = args.ShortDescription;
        recipe.Details = args.Details;
        recipe.LastModified = clock.NowUtcUnixSeconds();
        recipe.ConcurrencyTag = concurrencyTagProvider.NextTag();

        try
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);
            await QueueRecipeExtractionAfterUpdateAsync(dbContext, recipe, ct);

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ConflictResult();
        }

        recipeSearchExportStatusRepository.SignalExtractionWork();
        return new SuccessResult<RecipeDao>(DbObjectToRecipeDao(recipe, true));
    }

    /// <inheritdoc />
    public async Task<int> PurgeAllDueTrashedRecipesAsync(CancellationToken ct)
    {
        return await PurgeAllDueTrashedRecipesAsync(clock.NowUtcUnixSeconds(), ct);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAllDueTrashedRecipesAsync(long now, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        List<long> candidateIds = await dbContext
            .Recipes.AsNoTracking()
            .Where(r =>
                r.IsTrashed
                && r.UserPurgeAfter != null
                && r.UserPurgeAfter <= now
                && !dbContext.SearchExtractionTrackers.Any(tracker =>
                    tracker.RecipeFk == r.Id
                    && tracker.RowKind == SearchExportRowKind.Recipe
                    && tracker.ExtractionStatus != SearchExtractionStatus.Deleted
                )
            )
            .OrderBy(r => r.Id)
            .Select(r => r.Id)
            .ToListAsync(ct);

        int purged = 0;
        foreach (long recipeId in candidateIds)
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);

            RecipeDbObject? recipe = await dbContext
                .Recipes.AsNoTracking()
                .WithRecipeId(recipeId)
                .FirstOrDefaultAsync(ct);
            if (
                recipe is null
                || !recipe.IsTrashed
                || recipe.UserPurgeAfter is null
                || recipe.UserPurgeAfter > now
            )
            {
                continue;
            }

            bool trackerBlocksPurge = await dbContext.SearchExtractionTrackers.AnyAsync(
                tracker =>
                    tracker.RecipeFk == recipeId
                    && tracker.RowKind == SearchExportRowKind.Recipe
                    && tracker.ExtractionStatus != SearchExtractionStatus.Deleted,
                ct
            );
            if (trackerBlocksPurge)
            {
                continue;
            }

            await dbContext
                .SearchExtractionTrackers.Where(tracker =>
                    tracker.RecipeFk == recipeId && tracker.RowKind == SearchExportRowKind.Recipe
                )
                .ExecuteDeleteAsync(ct);
            await dbContext.Recipes.WithRecipeId(recipeId).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
            purged++;
        }

        return purged;
    }

    /// <inheritdoc />
    public async Task<int> PurgeAllPurgeableTrashedRecipesInBookAsync(
        long bookId,
        CancellationToken ct
    )
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        List<long> candidateIds = await dbContext
            .Recipes.AsNoTracking()
            .Where(r =>
                r.RecipeBookFk == bookId
                && r.IsTrashed
                && !dbContext.SearchExtractionTrackers.Any(tracker =>
                    tracker.RecipeFk == r.Id
                    && tracker.RowKind == SearchExportRowKind.Recipe
                    && tracker.ExtractionStatus != SearchExtractionStatus.Deleted
                )
            )
            .OrderBy(r => r.Id)
            .Select(r => r.Id)
            .ToListAsync(ct);

        int purged = 0;
        foreach (long recipeId in candidateIds)
        {
            using IDbContextTransaction transaction =
                await dbContext.Database.BeginTransactionAsync(ct);

            bool bookStillTrashed = await dbContext.RecipeBooks.AnyAsync(
                book => book.Id == bookId && book.TrashedTime != null,
                ct
            );
            RecipeDbObject? recipe = await dbContext
                .Recipes.AsNoTracking()
                .WithRecipeId(recipeId)
                .FirstOrDefaultAsync(ct);
            if (!bookStillTrashed || recipe is null || !recipe.IsTrashed)
            {
                continue;
            }

            bool trackerBlocksPurge = await dbContext.SearchExtractionTrackers.AnyAsync(
                tracker =>
                    tracker.RecipeFk == recipeId
                    && tracker.RowKind == SearchExportRowKind.Recipe
                    && tracker.ExtractionStatus != SearchExtractionStatus.Deleted,
                ct
            );
            if (trackerBlocksPurge)
            {
                continue;
            }

            await dbContext
                .SearchExtractionTrackers.Where(tracker =>
                    tracker.RecipeFk == recipeId && tracker.RowKind == SearchExportRowKind.Recipe
                )
                .ExecuteDeleteAsync(ct);
            await dbContext.Recipes.WithRecipeId(recipeId).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
            purged++;
        }

        return purged;
    }

    /// <inheritdoc />
    public async Task<bool> AnyRecipesInBookAsync(long bookId, CancellationToken ct)
    {
        using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        return await dbContext.Recipes.Where(r => r.RecipeBookFk == bookId).AnyAsync(ct);
    }

    /// <summary>
    /// Marks search extraction rows for <paramref name="recipe"/> as pending extraction for an edit.
    /// </summary>
    /// <param name="dbContext">the db connection</param>
    /// <param name="recipe">the recipe db object</param>
    /// <param name="ct">async cancellation token</param>
    private static async Task QueueRecipeExtractionAfterUpdateAsync(
        ApplicationDbContext dbContext,
        RecipeDbObject recipe,
        CancellationToken ct
    )
    {
        await dbContext
            .SearchExtractionTrackers.Where(row =>
                row.RecipeBookFk == recipe.RecipeBookFk
                && row.RowKind == SearchExportRowKind.Recipe
                && row.RecipeFk == recipe.Id
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(e => e.RetryCount, 0)
                        .SetProperty(e => e.NextRetryTime, (long?)null)
                        .SetProperty(
                            e => e.ExtractionStatus,
                            SearchExtractionStatus.PendingExtraction
                        )
                        .SetProperty(e => e.LeaseExpireTime, (long?)null)
                        .SetProperty(e => e.LeaseToken, (string?)null),
                ct
            );
    }

    /// <summary>
    /// Converts <paramref name="recipeDbObject"/> db object to <see cref="RecipeDao"/>
    /// </summary>
    /// <param name="recipeDbObject">the db object to convert</param>
    /// <param name="mayEdit">if the user is supposed to have edit status</param>
    /// <returns><see cref="RecipeDao"/> created from <paramref name="recipeDbObject"/></returns>
    private static RecipeDao DbObjectToRecipeDao(RecipeDbObject recipeDbObject, bool mayEdit) =>
        new()
        {
            Id = recipeDbObject.Id,
            Name = recipeDbObject.Name,
            ShortDescription = recipeDbObject.ShortDescription,
            ConcurrencyTag = recipeDbObject.ConcurrencyTag,
            LastModified = Instant.FromUnixTimeSeconds(recipeDbObject.LastModified),
            Created = Instant.FromUnixTimeSeconds(recipeDbObject.Created),
            BookId = recipeDbObject.RecipeBookFk,
            Details = recipeDbObject.Details,
            MayEdit = mayEdit,
        };

    /// <inheritdoc />
    public async Task<
        DatabaseResultVariant<SuccessResult<RecipeListEntryDao>, NotFoundResult>
    > GetRecipeListEntryAsync(long recipeId, long userId, CancellationToken ct)
    {
        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(ct);
        var recipe = await dbContext
            .Recipes.AsNoTracking()
            .WithRecipeId(recipeId)
            .NotTrashed()
            .Select(r => new RecipeListEntryDao()
            {
                Id = r.Id,
                Name = r.Name,
                ShortDescription = r.ShortDescription,
                BookId = r.RecipeBookFk,
                ConcurrencyTag = r.ConcurrencyTag,
            })
            .FirstOrDefaultAsync(ct);

        if (recipe is null)
        {
            return new NotFoundResult();
        }

        BookWithMaterializedPermissions? bookLookup =
            await dbContext.GetBookWithUserPermissionsAsync(recipe.BookId, userId, ct);

        if (bookLookup is null || !bookLookup.PermissionFlags.MayViewBook)
        {
            return new NotFoundResult();
        }

        return new SuccessResult<RecipeListEntryDao>(recipe);
    }

    private static ValidationFailureResult MakeValidationError(string key, string value)
    {
        return new ValidationFailureResult(new Dictionary<string, string[]> { { key, [value] } });
    }
}
