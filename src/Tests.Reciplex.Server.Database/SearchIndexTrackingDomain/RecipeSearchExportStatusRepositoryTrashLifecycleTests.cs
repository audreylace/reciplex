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
    private const long Day = 24 * 60 * 60;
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
            leaseExpireTime: Timestamp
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
    public async Task RecordRowDeletionFailedAsync_RestoredWhileLeased_ReleasesLeaseAndPreservesStatus()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction,
            leaseToken: LeaseToken,
            leaseExpireTime: Timestamp
        );

        int updated = await _repository.RecordRowDeletionFailedAsync(
            trackerId,
            20,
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
    public async Task RecordRowDeletionFailedAsync_BelowCap_ReleasesLeaseAndUsesExponentialBackoff()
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
            retryCount: 10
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
        Assert.Equal(11, tracker.RetryCount);
        Assert.Equal(Now + 1024, tracker.NextRetryTime);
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
            SearchExtractionStatus.PendingDelete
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
        long deletedTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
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

        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(deletedTrackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task AbandonExpiredPendingDeletesAsync_OnlyDropsExpiredEntities()
    {
        long expiredBookId = await AddBookAsync(trashedTime: Timestamp, purgeAfter: Timestamp);
        long futureBookId = await AddBookAsync(trashedTime: Timestamp, purgeAfter: Timestamp + 100);
        long expiredTrackerId = await AddTrackerAsync(
            expiredBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete
        );
        long futureTrackerId = await AddTrackerAsync(
            futureBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete
        );

        int removed = await _repository.AbandonExpiredPendingDeletesAsync(CancellationToken.None);

        Assert.Equal(1, removed);
        Assert.False(await TrackerExistsAsync(expiredTrackerId));
        Assert.True(await TrackerExistsAsync(futureTrackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_ConfirmedDeletionAtDeadline_RemovesRow()
    {
        long bookId = await AddBookAsync(trashedTime: Timestamp, purgeAfter: Timestamp);
        long trackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(1, result.ConfirmedCount);
        Assert.Equal(0, result.AbandonedCount);
        Assert.False(await TrackerExistsAsync(trackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_UnconfirmedDeletionBelowMaxAttempts_IsRetained()
    {
        long bookId = await AddBookAsync(trashedTime: Timestamp, purgeAfter: Timestamp);
        long trackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete,
            retryCount: 19
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(0, result.ConfirmedCount);
        Assert.Equal(0, result.AbandonedCount);
        Assert.True(await TrackerExistsAsync(trackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_ExhaustedDeletionBeforeRetentionExpires_IsRetained()
    {
        long bookId = await AddBookAsync(trashedTime: Timestamp, purgeAfter: Timestamp + 100);
        long trackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(0, result.AbandonedCount);
        Assert.True(await TrackerExistsAsync(trackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_ExhaustedDeletionAtDeadline_IsAbandoned()
    {
        long deadline = Timestamp - Day;
        long bookId = await AddBookAsync(trashedTime: deadline, purgeAfter: deadline);
        long recipeId = await AddRecipeAsync(bookId, bookTrashedTime: deadline, isTrashed: true);
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20
        );
        long recipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(2, result.AbandonedCount);
        Assert.False(await TrackerExistsAsync(bookTrackerId));
        Assert.False(await TrackerExistsAsync(recipeTrackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_RecipesInActiveBook_UsesIndividualDeadlines()
    {
        long bookId = await AddBookAsync();
        long confirmedRecipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Timestamp - 1000,
            userPurgeAfter: Timestamp,
            isTrashed: true
        );
        long abandonedRecipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Timestamp - 1000,
            userPurgeAfter: Timestamp - 1,
            isTrashed: true
        );
        long confirmedTrackerId = await AddTrackerAsync(
            bookId,
            confirmedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );
        long abandonedTrackerId = await AddTrackerAsync(
            bookId,
            abandonedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(1, result.ConfirmedCount);
        Assert.Equal(1, result.AbandonedCount);
        Assert.False(await TrackerExistsAsync(confirmedTrackerId));
        Assert.False(await TrackerExistsAsync(abandonedTrackerId));
    }

    [Fact]
    public async Task CleanupTrackersAsync_ActiveEntities_RetainsTrackers()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete,
            retryCount: 20
        );
        long recipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );

        SearchTrackerCleanupResult result = await _repository.CleanupTrackersAsync(
            20,
            CancellationToken.None
        );

        Assert.Equal(0, result.ConfirmedCount);
        Assert.Equal(0, result.AbandonedCount);
        Assert.True(await TrackerExistsAsync(bookTrackerId));
        Assert.True(await TrackerExistsAsync(recipeTrackerId));
    }

    private async Task<long> AddBookAsync(long? trashedTime = null, long? purgeAfter = null)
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
            PurgeAfter = purgeAfter,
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
        long? bookTrashedTime = null,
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
            BookTrashedTime = bookTrashedTime,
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

    private async Task<bool> TrackerExistsAsync(long trackerId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.SearchExtractionTrackers.AnyAsync(t => t.Id == trackerId);
    }
}
