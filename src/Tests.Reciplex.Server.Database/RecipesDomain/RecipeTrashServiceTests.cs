using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NodaTime;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Tests.Reciplex.Server.Database.RecipesDomain;

public sealed class RecipeTrashServiceTests : IAsyncLifetime
{
    private const long Now = 1_700_000_000;
    private const string RecipeTag = "recipe-tag";
    private const string NewTag = "new-tag";

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
    private IRecipeSearchExportStatusRepository _statusRepository = null!;
    private RecipesService _recipesService = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        ServiceCollection services = new();
        services.AddDbContextFactory<ApplicationDbContext>(options =>
            options.UseSqlite(_connection)
        );
        _serviceProvider = services.BuildServiceProvider();
        _dbFactory = _serviceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();

        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        await dbContext.Database.EnsureCreatedAsync();

        IClock clock = A.Fake<IClock>();
        A.CallTo(() => clock.GetCurrentInstant()).Returns(Instant.FromUnixTimeSeconds(Now));
        IConcurrencyTagProvider tags = A.Fake<IConcurrencyTagProvider>();
        A.CallTo(() => tags.NextTag()).Returns(NewTag);
        _statusRepository = A.Fake<IRecipeSearchExportStatusRepository>();

        _recipesService = new RecipesService(
            _dbFactory,
            clock,
            tags,
            _statusRepository,
            Options.Create(new TrashOptions { Retention = TimeSpan.FromDays(3) })
        );
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task QueueRecipeDeleteAsync_ActiveRecipe_TrashesRecipeAndQueuesTracker()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExtractionStatus.Extracted,
            leaseToken: "lease",
            leaseExpireTime: Now + 50,
            retryCount: 4,
            nextRetryTime: Now - 10
        );

        var result = await _recipesService.QueueRecipeDeleteAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeDbObject recipe = await LoadRecipeAsync(recipeId);
        Assert.Equal(Now, recipe.UserTrashedTime);
        Assert.Equal(Now + (long)TimeSpan.FromDays(3).TotalSeconds, recipe.UserPurgeAfter);
        Assert.Null(recipe.BookTrashedTime);
        Assert.True(recipe.IsTrashed);
        Assert.Equal(Now, recipe.LastModified);
        Assert.Equal(NewTag, recipe.ConcurrencyTag);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        Assert.Equal(0, tracker.RetryCount);
        Assert.Null(tracker.NextRetryTime);
        Assert.Equal("lease", tracker.LeaseToken);
        Assert.Equal(Now + 50, tracker.LeaseExpireTime);
        A.CallTo(() => _statusRepository.SignalDeletionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task QueueRecipeDeleteAsync_TrashedRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.QueueRecipeDeleteAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeAsync_IndividuallyTrashedRecipe_PreservesLeaseAndQueuesExtraction()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long bookId = await AddBookAsync(ownerId);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 1000,
            isTrashed: true
        );
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExtractionStatus.Deleted,
            leaseToken: "lease",
            leaseExpireTime: Now + 75,
            retryCount: 5,
            nextRetryTime: Now + 20
        );

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            editorId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeDbObject recipe = await LoadRecipeAsync(recipeId);
        Assert.Null(recipe.UserTrashedTime);
        Assert.Null(recipe.UserPurgeAfter);
        Assert.False(recipe.IsTrashed);
        Assert.Equal(Now, recipe.LastModified);
        Assert.Equal(NewTag, recipe.ConcurrencyTag);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingExtraction, tracker.ExtractionStatus);
        Assert.Equal(0, tracker.RetryCount);
        Assert.Null(tracker.NextRetryTime);
        Assert.Equal("lease", tracker.LeaseToken);
        Assert.Equal(Now + 75, tracker.LeaseExpireTime);
        A.CallTo(() => _statusRepository.SignalExtractionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreRecipeAsync_AfterRetentionExpired_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now - 1,
            isTrashed: true
        );
        await AddTrackerAsync(bookId, recipeId, SearchExtractionStatus.PendingDelete);

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
        RecipeDbObject recipe = await LoadRecipeAsync(recipeId);
        Assert.True(recipe.IsTrashed);
        Assert.Equal(Now - 100, recipe.UserTrashedTime);
    }

    [Fact]
    public async Task RestoreRecipeAsync_TrashedBookPastDeadline_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 100, purgeAfter: Now - 1);
        long recipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 100,
            userTrashedTime: Now - 50,
            userPurgeAfter: Now + 500,
            isTrashed: true
        );

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeAsync_MissingTracker_CreatesExtractionTracker()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 1000,
            isTrashed: true
        );

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        SearchExtractionStatusDbObject tracker = await (
            await _dbFactory.CreateDbContextAsync()
        ).SearchExtractionTrackers.SingleAsync(row =>
            row.RecipeFk == recipeId && row.RowKind == SearchExportRowKind.Recipe
        );
        Assert.Equal(SearchExtractionStatus.PendingExtraction, tracker.ExtractionStatus);
        Assert.Equal(bookId, tracker.RecipeBookFk);
    }

    [Fact]
    public async Task RestoreRecipeAsync_SharedViewer_ReturnsForbidden()
    {
        long ownerId = await AddUserAsync("Owner");
        long viewerId = await AddUserAsync("Viewer");
        long bookId = await AddBookAsync(ownerId);
        await AddAccessEntryAsync(bookId, viewerId, mayView: true, mayEdit: false, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 1000,
            isTrashed: true
        );

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            viewerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<ForbiddenResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeAsync_BookTrashedRecipe_KeepsRecipeTrashed()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 500,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 1000,
            isTrashed: true
        );
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExtractionStatus.PendingDelete
        );

        var editorResult = await _recipesService.RestoreRecipeAsync(
            recipeId,
            editorId,
            RecipeTag,
            CancellationToken.None
        );
        var ownerResult = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(editorResult.Result);
        Assert.IsType<EmptySuccessResult>(ownerResult.Result);
        RecipeDbObject recipe = await LoadRecipeAsync(recipeId);
        Assert.Null(recipe.UserTrashedTime);
        Assert.Null(recipe.UserPurgeAfter);
        Assert.Equal(Now - 500, recipe.BookTrashedTime);
        Assert.True(recipe.IsTrashed);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        A.CallTo(() => _statusRepository.SignalExtractionWork()).MustNotHaveHappened();
    }

    [Fact]
    public async Task RestoreRecipeAsync_BookOnlyTrashedRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        long recipeId = await AddRecipeAsync(bookId, bookTrashedTime: Now - 500, isTrashed: true);

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeAsync_ActiveRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(bookId);

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.RestoreRecipeAsync(
            recipeId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );

        ConflictResult conflict = Assert.IsType<ConflictResult>(result.Result);
        Assert.Equal(RecipeTag, conflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_SharedEditor_ReturnsForbidden()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long bookId = await AddBookAsync(ownerId);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.PermanentlyDeleteRecipeAsync(
            recipeId,
            editorId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<ForbiddenResult>(result.Result);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_BookTrashedRecipe_SetsUserDeadlineAndQueuesDeletion()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        long recipeId = await AddRecipeAsync(bookId, bookTrashedTime: Now - 500, isTrashed: true);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExtractionStatus.PendingExtraction,
            leaseToken: "lease",
            leaseExpireTime: Now + 50
        );

        var result = await _recipesService.PermanentlyDeleteRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeDbObject recipe = await LoadRecipeAsync(recipeId);
        Assert.Equal(Now, recipe.UserTrashedTime);
        Assert.Equal(Now, recipe.UserPurgeAfter);
        Assert.Equal(Now - 500, recipe.BookTrashedTime);
        Assert.True(recipe.IsTrashed);
        Assert.Equal(NewTag, recipe.ConcurrencyTag);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        Assert.Equal("lease", tracker.LeaseToken);
        A.CallTo(() => _statusRepository.SignalDeletionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_DeletedTracker_LeavesTrackerDeleted()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );
        long trackerId = await AddTrackerAsync(bookId, recipeId, SearchExtractionStatus.Deleted);

        var result = await _recipesService.PermanentlyDeleteRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(trackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeAsync_ActiveRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(bookId);

        var result = await _recipesService.PermanentlyDeleteRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetRecipeAsync_TrashedRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.GetRecipeAsync(
            recipeId,
            ownerId,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ListRecipesAsync_TrashedRecipeAndTrashedBookRecipes_AreExcluded()
    {
        long ownerId = await AddUserAsync("Owner");
        long activeBookId = await AddBookAsync(ownerId);
        long activeRecipeId = await AddRecipeAsync(activeBookId);
        await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );
        long trashedBookId = await AddBookAsync(ownerId, trashedTime: Now - 10);
        await AddRecipeAsync(trashedBookId, bookTrashedTime: Now - 10, isTrashed: true);

        var listResult = await _recipesService.ListRecipesAsync(
            ownerId,
            new ListRecipesArgs { ResultCount = 10, ResultOrder = RecordOrdering.ByIdIncreasing },
            CancellationToken.None
        );

        SuccessResult<List<RecipeListEntryDao>> success = Assert.IsType<
            SuccessResult<List<RecipeListEntryDao>>
        >(listResult.Result);
        RecipeListEntryDao entry = Assert.Single(success.Value);
        Assert.Equal(activeRecipeId, entry.Id);
    }

    [Fact]
    public async Task CreateRecipeAsync_TrashedBook_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 10);

        var result = await _recipesService.CreateRecipeAsync(
            bookId,
            ownerId,
            new CreateRecipeArgs
            {
                Name = "New",
                ShortDescription = "",
                Details = "",
            },
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task UpdateRecipeAsync_TrashedRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.UpdateRecipeAsync(
            recipeId,
            ownerId,
            RecipeTag,
            new UpdateRecipeArgs
            {
                Name = "Updated",
                ShortDescription = "",
                Details = "",
            },
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetRecipeListEntryAsync_TrashedRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        var result = await _recipesService.GetRecipeListEntryAsync(
            recipeId,
            ownerId,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task PurgeAllDueTrashedRecipesAsync_MixedRecipes_PurgesOnlyDueRecipesWithMissingTrackers()
    {
        long ownerId = await AddUserAsync("Owner");
        long activeBookId = await AddBookAsync(ownerId);
        long dueDeletedTrackerId = await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now - 1,
            isTrashed: true
        );
        long dueTrackerId = await AddTrackerAsync(
            activeBookId,
            dueDeletedTrackerId,
            SearchExtractionStatus.Deleted
        );
        long duePendingDeleteId = await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now - 1,
            isTrashed: true
        );
        long pendingDeleteTrackerId = await AddTrackerAsync(
            activeBookId,
            duePendingDeleteId,
            SearchExtractionStatus.PendingDelete
        );
        long dueMissingTrackerId = await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now - 1,
            isTrashed: true
        );
        long futureId = await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Now - 10,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );
        long trashedBookId = await AddBookAsync(ownerId, trashedTime: Now - 100);
        long bookOnlyTrashedId = await AddRecipeAsync(
            trashedBookId,
            bookTrashedTime: Now - 100,
            isTrashed: true
        );

        int purged = await _recipesService.PurgeAllDueTrashedRecipesAsync(CancellationToken.None);

        Assert.Equal(1, purged);
        Assert.NotNull(await FindRecipeAsync(dueDeletedTrackerId));
        Assert.NotNull(await FindTrackerAsync(dueTrackerId));
        Assert.NotNull(await FindRecipeAsync(duePendingDeleteId));
        Assert.NotNull(await FindTrackerAsync(pendingDeleteTrackerId));
        Assert.Null(await FindRecipeAsync(dueMissingTrackerId));
        Assert.NotNull(await FindRecipeAsync(futureId));
        Assert.NotNull(await FindRecipeAsync(bookOnlyTrashedId));
    }

    [Fact]
    public async Task PurgeAllPurgeableTrashedRecipesInBookAsync_MixedTrackers_PurgesOnlyTrackerlessRecipes()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 100, purgeAfter: Now - 1);
        long deletedTrackerRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 100,
            isTrashed: true
        );
        await AddTrackerAsync(bookId, deletedTrackerRecipeId, SearchExtractionStatus.Deleted);
        long pendingDeleteRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 100,
            isTrashed: true
        );
        await AddTrackerAsync(bookId, pendingDeleteRecipeId, SearchExtractionStatus.PendingDelete);
        long missingTrackerRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 100,
            isTrashed: true
        );

        int purged = await _recipesService.PurgeAllPurgeableTrashedRecipesInBookAsync(
            bookId,
            CancellationToken.None
        );

        Assert.Equal(1, purged);
        Assert.NotNull(await FindRecipeAsync(deletedTrackerRecipeId));
        Assert.NotNull(await FindRecipeAsync(pendingDeleteRecipeId));
        Assert.Null(await FindRecipeAsync(missingTrackerRecipeId));
    }

    [Fact]
    public async Task PurgeAllPurgeableTrashedRecipesInBookAsync_ActiveBook_DoesNotPurge()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 100,
            isTrashed: true
        );

        int purged = await _recipesService.PurgeAllPurgeableTrashedRecipesInBookAsync(
            bookId,
            CancellationToken.None
        );

        Assert.Equal(0, purged);
        Assert.NotNull(await FindRecipeAsync(recipeId));
    }

    [Fact]
    public async Task ListTrashedRecipesAsync_MixedRecipes_ReturnsIndividuallyTrashedInActiveEditableBooks()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long viewerId = await AddUserAsync("Viewer");
        long unreviewedEditorId = await AddUserAsync("Unreviewed");
        long otherId = await AddUserAsync("Other");
        long bookId = await AddBookAsync(ownerId);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        await AddAccessEntryAsync(bookId, viewerId, mayView: true, mayEdit: false, reviewed: true);
        await AddAccessEntryAsync(
            bookId,
            unreviewedEditorId,
            mayView: true,
            mayEdit: true,
            reviewed: false
        );

        long trashedRecipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now + 5,
            userPurgeAfter: Now + 105,
            isTrashed: true,
            concurrencyTag: "trashed-recipe"
        );
        await AddRecipeAsync(bookId);
        long trashedBookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 50);
        await AddRecipeAsync(
            trashedBookId,
            bookTrashedTime: Now,
            userTrashedTime: Now + 5,
            userPurgeAfter: Now + 105,
            isTrashed: true
        );
        long otherBookId = await AddBookAsync(otherId);
        await AddRecipeAsync(
            otherBookId,
            userTrashedTime: Now + 5,
            userPurgeAfter: Now + 105,
            isTrashed: true
        );

        var ownerResult = await _recipesService.ListTrashedRecipesAsync(
            ownerId,
            new ListRecipesArgs { ResultCount = 10, ResultOrder = RecordOrdering.ByIdIncreasing },
            CancellationToken.None
        );
        var editorResult = await _recipesService.ListTrashedRecipesAsync(
            editorId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );
        var viewerResult = await _recipesService.ListTrashedRecipesAsync(
            viewerId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );
        var unreviewedResult = await _recipesService.ListTrashedRecipesAsync(
            unreviewedEditorId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );
        var otherResult = await _recipesService.ListTrashedRecipesAsync(
            otherId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );

        TrashedRecipeDao ownerRecipe = Assert.Single(
            Assert.IsType<SuccessResult<List<TrashedRecipeDao>>>(ownerResult.Result).Value
        );
        Assert.Equal(trashedRecipeId, ownerRecipe.Recipe.Id);
        Assert.Equal("Recipe", ownerRecipe.Recipe.Name);
        Assert.Equal("", ownerRecipe.Recipe.ShortDescription);
        Assert.Equal(bookId, ownerRecipe.Recipe.BookId);
        Assert.Equal("Book", ownerRecipe.BookName);
        Assert.True(ownerRecipe.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 5), ownerRecipe.TrashedTime);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 105), ownerRecipe.PurgeAfter);
        Assert.Equal("trashed-recipe", ownerRecipe.Recipe.ConcurrencyTag);

        Assert.Single(
            Assert.IsType<SuccessResult<List<TrashedRecipeDao>>>(editorResult.Result).Value
        );
        Assert.Empty(
            Assert.IsType<SuccessResult<List<TrashedRecipeDao>>>(viewerResult.Result).Value
        );
        Assert.Empty(
            Assert.IsType<SuccessResult<List<TrashedRecipeDao>>>(unreviewedResult.Result).Value
        );
        Assert.Single(
            Assert.IsType<SuccessResult<List<TrashedRecipeDao>>>(otherResult.Result).Value
        );
    }

    [Fact]
    public async Task ListTrashedRecipesAsync_Paging_AppliesCursorAndOrder()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long firstId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now,
            userPurgeAfter: Now,
            isTrashed: true
        );
        long secondId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now,
            userPurgeAfter: Now,
            isTrashed: true
        );
        long thirdId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now,
            userPurgeAfter: Now,
            isTrashed: true
        );

        var firstPage = await _recipesService.ListTrashedRecipesAsync(
            ownerId,
            new ListRecipesArgs { ResultCount = 2, ResultOrder = RecordOrdering.ByIdIncreasing },
            CancellationToken.None
        );
        var secondPage = await _recipesService.ListTrashedRecipesAsync(
            ownerId,
            new ListRecipesArgs
            {
                AfterRecipeId = secondId,
                ResultCount = 2,
                ResultOrder = RecordOrdering.ByIdIncreasing,
            },
            CancellationToken.None
        );
        var decreasingPage = await _recipesService.ListTrashedRecipesAsync(
            ownerId,
            new ListRecipesArgs
            {
                BeforeRecipeId = thirdId,
                ResultCount = 2,
                ResultOrder = RecordOrdering.ByIdDecreasing,
            },
            CancellationToken.None
        );

        Assert.Equal(
            [firstId, secondId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeDao>>>(firstPage.Result)
                .Value.Select(r => r.Recipe.Id)
        );
        Assert.Equal(
            [thirdId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeDao>>>(secondPage.Result)
                .Value.Select(r => r.Recipe.Id)
        );
        Assert.Equal(
            [secondId, firstId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeDao>>>(decreasingPage.Result)
                .Value.Select(r => r.Recipe.Id)
        );
    }

    [Fact]
    public async Task ListRecipesInTrashedBookAsync_OwnedTrashedBook_ReturnsRecipesWithEffectivePurgeAfter()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 100);
        long bookTrashedRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now,
            isTrashed: true
        );
        long individuallyTrashedRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now,
            userTrashedTime: Now + 10,
            userPurgeAfter: Now + 500,
            isTrashed: true,
            concurrencyTag: "user-trashed"
        );

        var result = await _recipesService.ListRecipesInTrashedBookAsync(
            ownerId,
            bookId,
            new ListRecipesArgs { ResultCount = 10, ResultOrder = RecordOrdering.ByIdIncreasing },
            CancellationToken.None
        );

        SuccessResult<List<TrashedRecipeDao>> success = Assert.IsType<
            SuccessResult<List<TrashedRecipeDao>>
        >(result.Result);
        Assert.Equal(
            [bookTrashedRecipeId, individuallyTrashedRecipeId],
            success.Value.Select(r => r.Recipe.Id)
        );

        TrashedRecipeDao bookTrashed = success.Value[0];
        Assert.Equal(bookId, bookTrashed.Recipe.BookId);
        Assert.Equal("Book", bookTrashed.BookName);
        Assert.False(bookTrashed.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 100), bookTrashed.PurgeAfter);
        Assert.Equal("recipe-tag", bookTrashed.Recipe.ConcurrencyTag);

        TrashedRecipeDao individuallyTrashed = success.Value[1];
        Assert.True(individuallyTrashed.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 100), individuallyTrashed.PurgeAfter);
        Assert.Equal("user-trashed", individuallyTrashed.Recipe.ConcurrencyTag);
    }

    [Fact]
    public async Task ListRecipesInTrashedBookAsync_Paging_AppliesCursorAndOrder()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 100);
        long firstId = await AddRecipeAsync(bookId, bookTrashedTime: Now, isTrashed: true);
        await AddRecipeAsync(bookId, bookTrashedTime: Now, isTrashed: true);
        long thirdId = await AddRecipeAsync(bookId, bookTrashedTime: Now, isTrashed: true);

        var page = await _recipesService.ListRecipesInTrashedBookAsync(
            ownerId,
            bookId,
            new ListRecipesArgs
            {
                AfterRecipeId = firstId,
                ResultCount = 1,
                ResultOrder = RecordOrdering.ByIdDecreasing,
            },
            CancellationToken.None
        );

        SuccessResult<List<TrashedRecipeDao>> success = Assert.IsType<
            SuccessResult<List<TrashedRecipeDao>>
        >(page.Result);
        Assert.Equal([thirdId], success.Value.Select(r => r.Recipe.Id));
    }

    [Fact]
    public async Task ListRecipesInTrashedBookAsync_NotOwnedOrNotTrashed_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long otherId = await AddUserAsync("Other");
        long editorId = await AddUserAsync("Editor");
        long activeBookId = await AddBookAsync(ownerId);
        long trashedBookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 100);
        await AddAccessEntryAsync(
            trashedBookId,
            editorId,
            mayView: true,
            mayEdit: true,
            reviewed: true
        );

        var activeResult = await _recipesService.ListRecipesInTrashedBookAsync(
            ownerId,
            activeBookId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );
        var otherResult = await _recipesService.ListRecipesInTrashedBookAsync(
            otherId,
            trashedBookId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );
        var editorResult = await _recipesService.ListRecipesInTrashedBookAsync(
            editorId,
            trashedBookId,
            new ListRecipesArgs { ResultCount = 10 },
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(activeResult.Result);
        Assert.IsType<NotFoundResult>(otherResult.Result);
        Assert.IsType<NotFoundResult>(editorResult.Result);
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_IndividuallyTrashedInActiveBook_ReturnsFullDetailsForOwnerAndEditor()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long viewerId = await AddUserAsync("Viewer");
        long otherId = await AddUserAsync("Other");
        long bookId = await AddBookAsync(ownerId);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        await AddAccessEntryAsync(bookId, viewerId, mayView: true, mayEdit: false, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            name: "Tomato Soup",
            shortDescription: "Warm and comforting",
            details: "# Tomato Soup\n\nSimmer tomatoes.",
            created: Now - 20,
            lastModified: Now - 10,
            userTrashedTime: Now + 5,
            userPurgeAfter: Now + 105,
            isTrashed: true,
            concurrencyTag: "trashed-recipe"
        );

        var ownerResult = await _recipesService.GetTrashedRecipeAsync(
            ownerId,
            recipeId,
            CancellationToken.None
        );
        var editorResult = await _recipesService.GetTrashedRecipeAsync(
            editorId,
            recipeId,
            CancellationToken.None
        );
        var viewerResult = await _recipesService.GetTrashedRecipeAsync(
            viewerId,
            recipeId,
            CancellationToken.None
        );
        var otherResult = await _recipesService.GetTrashedRecipeAsync(
            otherId,
            recipeId,
            CancellationToken.None
        );

        TrashedRecipeDetailDao ownerRecipe = Assert
            .IsType<SuccessResult<TrashedRecipeDetailDao>>(ownerResult.Result)
            .Value;
        Assert.Equal(recipeId, ownerRecipe.Recipe.Id);
        Assert.Equal("Tomato Soup", ownerRecipe.Recipe.Name);
        Assert.Equal("Warm and comforting", ownerRecipe.Recipe.ShortDescription);
        Assert.Equal("# Tomato Soup\n\nSimmer tomatoes.", ownerRecipe.Recipe.Details);
        Assert.Equal(bookId, ownerRecipe.Recipe.BookId);
        Assert.Equal("Book", ownerRecipe.BookName);
        Assert.False(ownerRecipe.BookTrashed);
        Assert.True(ownerRecipe.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now - 20), ownerRecipe.Recipe.Created);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now - 10), ownerRecipe.Recipe.LastModified);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 5), ownerRecipe.TrashedTime);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 105), ownerRecipe.PurgeAfter);
        Assert.Equal("trashed-recipe", ownerRecipe.Recipe.ConcurrencyTag);

        TrashedRecipeDetailDao editorRecipe = Assert
            .IsType<SuccessResult<TrashedRecipeDetailDao>>(editorResult.Result)
            .Value;
        Assert.Equal(recipeId, editorRecipe.Recipe.Id);
        Assert.Equal(ownerRecipe.Recipe.Details, editorRecipe.Recipe.Details);

        Assert.IsType<NotFoundResult>(viewerResult.Result);
        Assert.IsType<NotFoundResult>(otherResult.Result);
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_RecipeInTrashedBook_ReturnsBookDeadlineForOwnerOnly()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long otherId = await AddUserAsync("Other");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 100);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);
        long recipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now,
            isTrashed: true,
            details: "# Book Recipe"
        );

        var ownerResult = await _recipesService.GetTrashedRecipeAsync(
            ownerId,
            recipeId,
            CancellationToken.None
        );
        var editorResult = await _recipesService.GetTrashedRecipeAsync(
            editorId,
            recipeId,
            CancellationToken.None
        );
        var otherResult = await _recipesService.GetTrashedRecipeAsync(
            otherId,
            recipeId,
            CancellationToken.None
        );

        TrashedRecipeDetailDao ownerRecipe = Assert
            .IsType<SuccessResult<TrashedRecipeDetailDao>>(ownerResult.Result)
            .Value;
        Assert.Equal("# Book Recipe", ownerRecipe.Recipe.Details);
        Assert.True(ownerRecipe.BookTrashed);
        Assert.False(ownerRecipe.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now), ownerRecipe.TrashedTime);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 100), ownerRecipe.PurgeAfter);

        Assert.IsType<NotFoundResult>(editorResult.Result);
        Assert.IsType<NotFoundResult>(otherResult.Result);
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_IndividuallyTrashedInTrashedBook_UsesEarliestDeadline()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now + 100);
        long recipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now,
            userTrashedTime: Now + 10,
            userPurgeAfter: Now + 500,
            isTrashed: true
        );

        var result = await _recipesService.GetTrashedRecipeAsync(
            ownerId,
            recipeId,
            CancellationToken.None
        );

        TrashedRecipeDetailDao recipe = Assert
            .IsType<SuccessResult<TrashedRecipeDetailDao>>(result.Result)
            .Value;
        Assert.True(recipe.BookTrashed);
        Assert.True(recipe.IndividuallyTrashed);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 10), recipe.TrashedTime);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 100), recipe.PurgeAfter);
    }

    [Fact]
    public async Task GetTrashedRecipeAsync_ActiveRecipe_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long recipeId = await AddRecipeAsync(bookId);

        var result = await _recipesService.GetTrashedRecipeAsync(
            ownerId,
            recipeId,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    private async Task<long> AddUserAsync(string displayName)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        UserDbObject user = new()
        {
            Subject = displayName,
            Authority = "authority",
            DisplayName = displayName,
            ConcurrencyTag = "user-tag",
            LastModified = Now,
            Created = Now,
        };
        dbContext.Add(user);
        await dbContext.SaveChangesAsync();
        return user.Id;
    }

    private async Task<long> AddBookAsync(
        long ownerId,
        long? trashedTime = null,
        long? purgeAfter = null
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        RecipeBookDbObject book = new()
        {
            Name = "Book",
            ShortDescription = "",
            LastModified = Now,
            Created = Now,
            ConcurrencyTag = "book-tag",
            OwnerFk = ownerId,
            TrashedTime = trashedTime,
            PurgeAfter = purgeAfter ?? (trashedTime is null ? null : Now + 1000),
        };
        dbContext.Add(book);
        await dbContext.SaveChangesAsync();
        return book.Id;
    }

    private async Task<long> AddRecipeAsync(
        long bookId,
        long? userTrashedTime = null,
        long? userPurgeAfter = null,
        long? bookTrashedTime = null,
        bool isTrashed = false,
        string concurrencyTag = RecipeTag,
        string name = "Recipe",
        string shortDescription = "",
        string details = "",
        long created = Now,
        long lastModified = Now
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        RecipeDbObject recipe = new()
        {
            Name = name,
            ShortDescription = shortDescription,
            Details = details,
            LastModified = lastModified,
            Created = created,
            ConcurrencyTag = concurrencyTag,
            RecipeBookFk = bookId,
            UserTrashedTime = userTrashedTime,
            UserPurgeAfter = userPurgeAfter,
            BookTrashedTime = bookTrashedTime,
            IsTrashed = isTrashed,
        };
        dbContext.Add(recipe);
        await dbContext.SaveChangesAsync();
        return recipe.Id;
    }

    private async Task AddAccessEntryAsync(
        long bookId,
        long userId,
        bool mayView,
        bool mayEdit,
        bool reviewed
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        dbContext.Add(
            new AdditionalBookUserAccessDbObject
            {
                RecipeBookFk = bookId,
                UserFk = userId,
                MayViewBook = mayView,
                MayEditBook = mayEdit,
                Reviewed = reviewed,
                LastModified = Now,
                Created = Now,
                ConcurrencyTag = "access-tag",
            }
        );
        await dbContext.SaveChangesAsync();
    }

    private async Task<long> AddTrackerAsync(
        long bookId,
        long recipeId,
        SearchExtractionStatus status,
        string? leaseToken = null,
        long? leaseExpireTime = null,
        int retryCount = 0,
        long? nextRetryTime = null
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        SearchExtractionStatusDbObject tracker = new()
        {
            RecipeBookFk = bookId,
            RecipeFk = recipeId,
            RowKind = SearchExportRowKind.Recipe,
            ExtractionStatus = status,
            LeaseToken = leaseToken,
            LeaseExpireTime = leaseExpireTime,
            RetryCount = retryCount,
            NextRetryTime = nextRetryTime,
        };
        dbContext.Add(tracker);
        await dbContext.SaveChangesAsync();
        return tracker.Id;
    }

    private async Task<RecipeDbObject> LoadRecipeAsync(long recipeId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.Recipes.AsNoTracking().SingleAsync(r => r.Id == recipeId);
    }

    private async Task<RecipeDbObject?> FindRecipeAsync(long recipeId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recipeId);
    }

    private async Task<SearchExtractionStatusDbObject> LoadTrackerAsync(long trackerId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext
            .SearchExtractionTrackers.AsNoTracking()
            .SingleAsync(t => t.Id == trackerId);
    }

    private async Task<SearchExtractionStatusDbObject?> FindTrackerAsync(long trackerId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext
            .SearchExtractionTrackers.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == trackerId);
    }
}
