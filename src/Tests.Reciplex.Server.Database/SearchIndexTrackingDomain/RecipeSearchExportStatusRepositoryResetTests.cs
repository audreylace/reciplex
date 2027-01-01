using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.SearchIndexTrackingDomain;

namespace Tests.Reciplex.Server.Database.SearchIndexTrackingDomain;

public sealed class RecipeSearchExportStatusRepositoryResetTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;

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

        _repository = new RecipeSearchExportStatusRepository(_dbFactory, A.Fake<IClock>());
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task ResetAllTrackingStatusesAsync_ExtractedRecipeRow_ResetsRowToPendingExtraction()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Extracted
        );

        SearchExportResetResult result = await _repository.ResetAllTrackingStatusesAsync(
            CancellationToken.None
        );

        Assert.Equal(1, result.PendingExtractionCount);
        Assert.Equal(0, result.PendingDeleteCount);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingExtraction, tracker.ExtractionStatus);
        AssertBookkeepingCleared(tracker);
    }

    [Fact]
    public async Task ResetAllTrackingStatusesAsync_DeletedRecipeRow_KeepsRowPendingDelete()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId, isDeleted: true);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Extracted
        );

        SearchExportResetResult result = await _repository.ResetAllTrackingStatusesAsync(
            CancellationToken.None
        );

        Assert.Equal(0, result.PendingExtractionCount);
        Assert.Equal(1, result.PendingDeleteCount);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        AssertBookkeepingCleared(tracker);
    }

    [Fact]
    public async Task ResetAllTrackingStatusesAsync_DeletedBookRow_KeepsRowPendingDelete()
    {
        long bookId = await AddBookAsync(isDeleted: true);
        long trackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted
        );

        SearchExportResetResult result = await _repository.ResetAllTrackingStatusesAsync(
            CancellationToken.None
        );

        Assert.Equal(0, result.PendingExtractionCount);
        Assert.Equal(1, result.PendingDeleteCount);

        SearchExtractionStatusDbObject tracker = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, tracker.ExtractionStatus);
        AssertBookkeepingCleared(tracker);
    }

    [Fact]
    public async Task ResetAllTrackingStatusesAsync_EffectiveTrashPredicate_ResetsRowsAndClearsLeases()
    {
        long activeBookId = await AddBookAsync();
        long trashedRecipeId = await AddRecipeAsync(activeBookId, isDeleted: true);
        long activeRecipeId = await AddRecipeAsync(activeBookId);
        long trashedRecipeTrackerId = await AddTrackerAsync(
            activeBookId,
            trashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );
        long activePendingDeleteTrackerId = await AddTrackerAsync(
            activeBookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete
        );
        long activeDeletedTrackerId = await AddTrackerAsync(
            activeBookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );
        long trashedBookId = await AddBookAsync(isDeleted: true);
        long trashedBookTrackerId = await AddTrackerAsync(
            trashedBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted
        );
        long activeBookTrackerId = await AddTrackerAsync(
            activeBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted
        );

        SearchExportResetResult result = await _repository.ResetAllTrackingStatusesAsync(
            CancellationToken.None
        );

        Assert.Equal(3, result.PendingExtractionCount);
        Assert.Equal(2, result.PendingDeleteCount);

        AssertTrackerStatus(
            await LoadTrackerAsync(trashedRecipeTrackerId),
            SearchExtractionStatus.PendingDelete
        );
        AssertTrackerStatus(
            await LoadTrackerAsync(trashedBookTrackerId),
            SearchExtractionStatus.PendingDelete
        );
        AssertTrackerStatus(
            await LoadTrackerAsync(activePendingDeleteTrackerId),
            SearchExtractionStatus.PendingExtraction
        );
        AssertTrackerStatus(
            await LoadTrackerAsync(activeDeletedTrackerId),
            SearchExtractionStatus.PendingExtraction
        );
        AssertTrackerStatus(
            await LoadTrackerAsync(activeBookTrackerId),
            SearchExtractionStatus.PendingExtraction
        );
    }

    private static void AssertTrackerStatus(
        SearchExtractionStatusDbObject tracker,
        SearchExtractionStatus expectedStatus
    )
    {
        Assert.Equal(expectedStatus, tracker.ExtractionStatus);
        AssertBookkeepingCleared(tracker);
    }

    private static void AssertBookkeepingCleared(SearchExtractionStatusDbObject tracker)
    {
        Assert.Equal(0, tracker.RetryCount);
        Assert.Null(tracker.NextRetryTime);
        Assert.Null(tracker.LeaseToken);
        Assert.Null(tracker.LeaseExpireTime);
    }

    private async Task<long> AddBookAsync(bool isDeleted = false)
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
            TrashedTime = isDeleted ? Timestamp : null,
            PurgeAfter = isDeleted ? Timestamp : null,
        };

        dbContext.Add(owner);
        dbContext.Add(book);
        await dbContext.SaveChangesAsync();

        return book.Id;
    }

    private async Task<long> AddRecipeAsync(long bookId, bool isDeleted = false)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();

        RecipeDbObject recipe = new()
        {
            Name = "recipe",
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "recipe-tag",
            RecipeBookFk = bookId,
            UserTrashedTime = isDeleted ? Timestamp : null,
            UserPurgeAfter = isDeleted ? Timestamp : null,
            IsTrashed = isDeleted,
        };

        dbContext.Add(recipe);
        await dbContext.SaveChangesAsync();

        return recipe.Id;
    }

    private async Task<long> AddTrackerAsync(
        long bookId,
        long? recipeId,
        SearchExportRowKind rowKind,
        SearchExtractionStatus status
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();

        SearchExtractionStatusDbObject tracker = new()
        {
            RecipeBookFk = bookId,
            RecipeFk = recipeId,
            RowKind = rowKind,
            ExtractionStatus = status,
            RetryCount = 5,
            NextRetryTime = Timestamp,
            LeaseToken = "lease-token",
            LeaseExpireTime = Timestamp,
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
            .SingleAsync(e => e.Id == trackerId);
    }
}
