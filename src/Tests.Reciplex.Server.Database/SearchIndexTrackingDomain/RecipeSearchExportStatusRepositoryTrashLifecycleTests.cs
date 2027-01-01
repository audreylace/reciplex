using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Tests.Reciplex.Server.Database.SearchIndexTrackingDomain;

public sealed class RecipeSearchExportStatusRepositoryTrashLifecycleTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;
    private const long Now = Timestamp + 1;
    private const string LeaseToken = "lease-token";

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
    private RecipeSearchExportStatusRepository _repository = null!;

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

        await using (ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync())
        {
            await dbContext.Database.EnsureCreatedAsync();
        }

        IClock clock = A.Fake<IClock>();
        A.CallTo(() => clock.GetCurrentInstant()).Returns(Instant.FromUnixTimeSeconds(Now));
        _repository = new RecipeSearchExportStatusRepository(_dbFactory, clock);
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task FinishRowsDeletionAsync_PendingDeleteLeasedRow_RetainsRowAsDeleted()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 4,
            nextRetryTime: Timestamp
        );

        int updated = await _repository.FinishRowsDeletionAsync(
            [trackerId],
            LeaseToken,
            CancellationToken.None
        );

        Assert.Equal(1, updated);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.Deleted, tracker.ExtractionStatus);
        Assert.Null(tracker.LeaseToken);
        Assert.Null(tracker.LeaseExpireTime);
        Assert.Equal(0, tracker.RetryCount);
        Assert.Null(tracker.NextRetryTime);
    }

    [Fact]
    public async Task FinishRowsDeletionAsync_RestoredWhileLeased_ReleasesLeaseAndPreservesStatus()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 0,
            nextRetryTime: null
        );

        int updated = await _repository.FinishRowsDeletionAsync(
            [trackerId],
            LeaseToken,
            CancellationToken.None
        );

        Assert.Equal(0, updated);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingExtraction, tracker.ExtractionStatus);
        Assert.Null(tracker.LeaseToken);
        Assert.Null(tracker.LeaseExpireTime);
    }

    [Fact]
    public async Task GetRowsToDeleteAsync_RetryAtCap_IsExcluded()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20,
            nextRetryTime: null
        );

        List<long> rows = await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None);

        Assert.Empty(rows);
    }

    [Fact]
    public async Task GetRowsToDeleteAsync_LeasedOrFutureBackoffRows_AreExcluded()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long dueId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            nextRetryTime: null
        );
        await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp
        );
        await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            nextRetryTime: Now + 100
        );

        List<long> rows = await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None);

        Assert.Equal([dueId], rows);
    }

    [Fact]
    public async Task MarkRowsWithMaxDeleteAttemptsDeletedAsync_RowsAtCap_MarksDeletedAndClearsRetry()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 50,
            nextRetryTime: Timestamp
        );

        int markedDeleted = await _repository.MarkRowsWithMaxDeleteAttemptsDeletedAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(1, markedDeleted);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.Deleted, tracker.ExtractionStatus);
        Assert.Equal(0, tracker.RetryCount);
        Assert.Null(tracker.NextRetryTime);
        Assert.Null(tracker.LeaseToken);
        Assert.Null(tracker.LeaseExpireTime);
    }

    [Fact]
    public async Task MarkRowsWithMaxDeleteAttemptsDeletedAsync_BelowCapOrLeased_IsExcluded()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long belowCapId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 19,
            nextRetryTime: null
        );
        long leasedId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 20,
            nextRetryTime: null
        );

        int markedDeleted = await _repository.MarkRowsWithMaxDeleteAttemptsDeletedAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(0, markedDeleted);
        SearchExtractionStatusDbObject belowCap = await LoadTrackerAsync(belowCapId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, belowCap.ExtractionStatus);
        Assert.Equal(19, belowCap.RetryCount);
        SearchExtractionStatusDbObject leased = await LoadTrackerAsync(leasedId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, leased.ExtractionStatus);
        Assert.Equal(20, leased.RetryCount);
        Assert.Equal(LeaseToken, leased.LeaseToken);
    }

    [Fact]
    public async Task RecordRowDeletionFailedAsync_BelowCap_ReleasesLeaseAndUsesBackoff()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 7,
            nextRetryTime: null
        );

        int updated = await _repository.RecordRowDeletionFailedAsync(
            trackerId,
            20,
            LeaseToken,
            CancellationToken.None
        );

        Assert.Equal(1, updated);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        Assert.Null(tracker.LeaseToken);
        Assert.Null(tracker.LeaseExpireTime);
        Assert.Equal(8, tracker.RetryCount);
        Assert.Equal(Now + 128, tracker.NextRetryTime);
    }

    [Fact]
    public async Task RecordRowDeletionFailedAsync_AtCap_CapsRetryCountAndBackoff()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 20,
            nextRetryTime: null
        );

        int updated = await _repository.RecordRowDeletionFailedAsync(
            trackerId,
            20,
            LeaseToken,
            CancellationToken.None
        );

        Assert.Equal(1, updated);
        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        Assert.Equal(20, tracker.RetryCount);
        Assert.Equal(Now + 300, tracker.NextRetryTime);
    }

    [Fact]
    public async Task MarkUnleasedPendingDeleteRowsDeletedAsync_UnleasedPendingDelete_TransitionsToDeleted()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long unleasedId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 3,
            nextRetryTime: Timestamp
        );
        long leasedId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 5
        );

        int updated = await _repository.MarkUnleasedPendingDeleteRowsDeletedAsync(
            CancellationToken.None
        );

        Assert.Equal(1, updated);
        SearchExtractionStatusDbObject unleased = await LoadTrackerAsync(unleasedId);
        Assert.Equal(SearchExtractionStatus.Deleted, unleased.ExtractionStatus);
        Assert.Equal(0, unleased.RetryCount);
        Assert.Null(unleased.NextRetryTime);

        SearchExtractionStatusDbObject leased = await LoadTrackerAsync(leasedId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, leased.ExtractionStatus);
        Assert.Equal(LeaseToken, leased.LeaseToken);
        Assert.Equal(5, leased.RetryCount);
    }

    [Fact]
    public async Task SetBookAndRecipesAsPendingDeleteAsync_MixedRows_QueuesRowsWithoutDowngradingDeleted()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 4,
            nextRetryTime: Timestamp
        );
        long recipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction,
            retryCount: 3,
            nextRetryTime: Timestamp
        );
        long deletedTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );
        long pendingDeleteTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 2
        );

        bool updated = await _repository.SetBookAndRecipesAsPendingDeleteAsync(
            bookId,
            CancellationToken.None
        );

        Assert.True(updated);
        SearchExtractionStatusDbObject bookTracker = await LoadTrackerAsync(bookTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, bookTracker.ExtractionStatus);
        Assert.Equal(LeaseToken, bookTracker.LeaseToken);
        Assert.Equal(Timestamp, bookTracker.LeaseExpireTime);
        Assert.Equal(0, bookTracker.RetryCount);
        Assert.Null(bookTracker.NextRetryTime);

        SearchExtractionStatusDbObject recipeTracker = await LoadTrackerAsync(recipeTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, recipeTracker.ExtractionStatus);
        Assert.Null(recipeTracker.LeaseToken);

        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(deletedTrackerId)).ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            (await LoadTrackerAsync(pendingDeleteTrackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task CrossSyncRecipesDeletionStatusAsync_TrashedRecipesAndBooks_QueuePendingDeleteIncludingDeletedRows()
    {
        long activeBookId = await AddBookAsync();
        long trashedRecipeId = await AddRecipeAsync(
            activeBookId,
            userTrashedTime: Timestamp,
            userPurgeAfter: Timestamp,
            isTrashed: true
        );
        long trashedRecipeTrackerId = await AddTrackerAsync(
            activeBookId,
            trashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 4,
            nextRetryTime: Timestamp
        );
        long activeRecipeId = await AddRecipeAsync(activeBookId);
        long activeRecipeTrackerId = await AddTrackerAsync(
            activeBookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction
        );
        long trashedBookId = await AddBookAsync(trashedTime: Timestamp);
        long trashedBookTrackerId = await AddTrackerAsync(
            trashedBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 3,
            nextRetryTime: Timestamp
        );
        long activeBookTrackerId = await AddTrackerAsync(
            activeBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted
        );

        int updated = await _repository.CrossSyncRecipesDeletionStatusAsync(CancellationToken.None);

        Assert.Equal(2, updated);
        SearchExtractionStatusDbObject trashedRecipeTracker = await LoadTrackerAsync(
            trashedRecipeTrackerId
        );
        Assert.Equal(SearchExtractionStatus.PendingDelete, trashedRecipeTracker.ExtractionStatus);
        Assert.Equal(LeaseToken, trashedRecipeTracker.LeaseToken);
        Assert.Equal(Timestamp, trashedRecipeTracker.LeaseExpireTime);
        Assert.Equal(0, trashedRecipeTracker.RetryCount);
        Assert.Null(trashedRecipeTracker.NextRetryTime);

        SearchExtractionStatusDbObject trashedBookTracker = await LoadTrackerAsync(
            trashedBookTrackerId
        );
        Assert.Equal(SearchExtractionStatus.PendingDelete, trashedBookTracker.ExtractionStatus);
        Assert.Equal(LeaseToken, trashedBookTracker.LeaseToken);
        Assert.Equal(Timestamp, trashedBookTracker.LeaseExpireTime);

        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            (await LoadTrackerAsync(activeRecipeTrackerId)).ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.Extracted,
            (await LoadTrackerAsync(activeBookTrackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task CrossSyncRecipesDeletionStatusAsync_ActiveBookWithTrashedRecipe_RestoresOnlyBook()
    {
        long bookId = await AddBookAsync();
        long trashedRecipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Timestamp,
            userPurgeAfter: Timestamp,
            isTrashed: true
        );
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted
        );
        long trashedRecipeTrackerId = await AddTrackerAsync(
            bookId,
            trashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete
        );

        int updated = await _repository.CrossSyncRecipesDeletionStatusAsync(CancellationToken.None);

        Assert.Equal(1, updated);
        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            (await LoadTrackerAsync(bookTrackerId)).ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            (await LoadTrackerAsync(trashedRecipeTrackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task CrossSyncRecipesDeletionStatusAsync_ActiveRecipesAndBooks_RestorePendingExtractionFromDeletion()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long pendingDeleteTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp,
            retryCount: 5,
            nextRetryTime: Timestamp
        );
        long deletedRecipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );
        long deletedBookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp
        );

        int updated = await _repository.CrossSyncRecipesDeletionStatusAsync(CancellationToken.None);

        Assert.Equal(3, updated);
        SearchExtractionStatusDbObject pendingDeleteTracker = await LoadTrackerAsync(
            pendingDeleteTrackerId
        );
        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            pendingDeleteTracker.ExtractionStatus
        );
        Assert.Equal(LeaseToken, pendingDeleteTracker.LeaseToken);
        Assert.Equal(Timestamp, pendingDeleteTracker.LeaseExpireTime);
        Assert.Equal(0, pendingDeleteTracker.RetryCount);
        Assert.Null(pendingDeleteTracker.NextRetryTime);

        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            (await LoadTrackerAsync(deletedRecipeTrackerId)).ExtractionStatus
        );
        SearchExtractionStatusDbObject deletedBookTracker = await LoadTrackerAsync(
            deletedBookTrackerId
        );
        Assert.Equal(SearchExtractionStatus.PendingExtraction, deletedBookTracker.ExtractionStatus);
        Assert.Equal(LeaseToken, deletedBookTracker.LeaseToken);
    }

    [Fact]
    public async Task AreBookAndRecipesDeletedAsync_MixedTrackers_RequiresAllDeletedOrAbsent()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted
        );
        long recipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );

        Assert.True(
            await _repository.AreBookAndRecipesDeletedAsync(bookId, CancellationToken.None)
        );

        await UpdateTrackerStatusAsync(recipeTrackerId, SearchExtractionStatus.PendingDelete);
        Assert.False(
            await _repository.AreBookAndRecipesDeletedAsync(bookId, CancellationToken.None)
        );

        await UpdateTrackerStatusAsync(recipeTrackerId, SearchExtractionStatus.Deleted);
        await UpdateTrackerStatusAsync(bookTrackerId, SearchExtractionStatus.PendingExtraction);
        Assert.False(
            await _repository.AreBookAndRecipesDeletedAsync(bookId, CancellationToken.None)
        );
    }

    [Fact]
    public async Task AreBookAndRecipesDeletedAsync_NoTrackers_ReturnsTrue()
    {
        long bookId = await AddBookAsync();

        Assert.True(
            await _repository.AreBookAndRecipesDeletedAsync(bookId, CancellationToken.None)
        );
    }

    private async Task<long> AddBookAsync(long? trashedTime = null)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        UserDbObject owner = new()
        {
            Subject = "subject",
            Authority = "authority",
            ConcurrencyTag = "user-tag",
            LastModified = Timestamp,
            Created = Timestamp,
        };
        RecipeBookDbObject book = new()
        {
            Name = "book",
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "book-tag",
            Owner = owner,
            TrashedTime = trashedTime,
            PurgeAfter = trashedTime is null ? null : Timestamp,
        };
        dbContext.Add(owner);
        dbContext.Add(book);
        await dbContext.SaveChangesAsync();
        return book.Id;
    }

    private async Task<long> AddRecipeAsync(
        long bookId,
        long? userTrashedTime = null,
        long? userPurgeAfter = null,
        bool isTrashed = false
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        RecipeDbObject recipe = new()
        {
            Name = "recipe",
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "recipe-tag",
            RecipeBookFk = bookId,
            UserTrashedTime = userTrashedTime,
            UserPurgeAfter = userPurgeAfter,
            IsTrashed = isTrashed,
        };
        dbContext.Add(recipe);
        await dbContext.SaveChangesAsync();
        return recipe.Id;
    }

    private async Task<long> AddTrackerAsync(
        long bookId,
        long? recipeId,
        SearchExportRowKind rowKind,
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
            RowKind = rowKind,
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

    private async Task<SearchExtractionStatusDbObject> LoadTrackerAsync(long trackerId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext
            .SearchExtractionTrackers.AsNoTracking()
            .SingleAsync(t => t.Id == trackerId);
    }

    private async Task UpdateTrackerStatusAsync(long trackerId, SearchExtractionStatus status)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        await dbContext
            .SearchExtractionTrackers.Where(t => t.Id == trackerId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExtractionStatus, status));
    }
}
