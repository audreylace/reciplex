using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NodaTime;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database.SearchIndexTrackingDomain;

public sealed class RecipeSearchExportStatusRepositoryDeletionLeaseTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;
    private const string LeaseToken = "lease-token";
    private const string BookConcurrencyTag = "book-tag";
    private const string RecipeConcurrencyTag = "recipe-tag";

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
    private RecipeSearchExportStatusRepository _repository = null!;
    private IClock _clock = null!;
    private IConcurrencyTagProvider _tagProvider = null!;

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

        _clock = A.Fake<IClock>();
        A.CallTo(() => _clock.GetCurrentInstant())
            .Returns(Instant.FromUnixTimeSeconds(Timestamp + 1));

        _tagProvider = A.Fake<IConcurrencyTagProvider>();
        A.CallTo(() => _tagProvider.NextTag()).Returns("next-tag");

        _repository = new RecipeSearchExportStatusRepository(_dbFactory, _clock);
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task QueueRecipeDeleteAsync_InFlightRecipeExport_QueuesTrackerForPendingDelete()
    {
        long bookId = await AddBookAsync();
        long ownerId = await LoadBookOwnerIdAsync(bookId);
        long recipeId = await AddRecipeAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction
        );

        RecipesService recipesService = new(
            _dbFactory,
            _clock,
            _tagProvider,
            _repository,
            Options.Create(new TrashOptions())
        );

        var result = await recipesService.QueueRecipeDeleteAsync(
            recipeId,
            ownerId,
            RecipeConcurrencyTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        await AssertDeletionWaitsForLeaseReleaseAsync(trackerId);
    }

    [Fact]
    public async Task QueueRecipeBookDeleteAsync_InFlightBookExport_QueuesTrackerForPendingDelete()
    {
        long bookId = await AddBookAsync();
        long ownerId = await LoadBookOwnerIdAsync(bookId);
        long trackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingExtraction
        );

        RecipeBooksService booksService = new(
            _clock,
            _tagProvider,
            _dbFactory,
            _repository,
            A.Fake<IUsersService>(),
            Options.Create(new TrashOptions())
        );

        var result = await booksService.QueueRecipeBookIntoTrashAsync(
            bookId,
            ownerId,
            BookConcurrencyTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        await AssertDeletionWaitsForLeaseReleaseAsync(trackerId);
    }

    [Fact]
    public async Task SetBookAndRecipesAsPendingDeleteAsync_ExtractedRows_QueuesRowsBehindActiveLeases()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted
        );
        long recipeTrackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Extracted
        );

        bool updated = await _repository.SetBookAndRecipesAsPendingDeleteAsync(
            bookId,
            CancellationToken.None
        );

        Assert.True(updated);
        Assert.Empty(await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None));

        await ReleasePendingDeleteLeasesAsync(bookTrackerId, recipeTrackerId);

        Assert.Equal(
            [bookTrackerId, recipeTrackerId],
            await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None)
        );
    }

    [Fact]
    public async Task CrossSyncRecipesDeletionStatusAsync_InFlightRecipeExport_QueuesTrackerForPendingDelete()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId, isDeleted: true);
        long trackerId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Extracted
        );

        int updated = await _repository.CrossSyncRecipesDeletionStatusAsync(CancellationToken.None);

        Assert.Equal(1, updated);
        await AssertDeletionWaitsForLeaseReleaseAsync(trackerId);
    }

    [Fact]
    public async Task ReleaseLeasesForPendingDeleteAsync_MixedTrackerStates_ReleasesOnlyMatchingPendingDeleteLease()
    {
        long bookId = await AddBookAsync();
        long recipeId = await AddRecipeAsync(bookId);
        long pendingDeleteId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete
        );
        long pendingExtractionId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction
        );
        long otherLeaseId = await AddTrackerAsync(
            bookId,
            recipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            "other-lease-token"
        );

        int released = await _repository.ReleaseLeasesForPendingDeleteAsync(
            [pendingDeleteId, pendingExtractionId, otherLeaseId],
            LeaseToken,
            CancellationToken.None
        );

        Assert.Equal(1, released);

        SearchExtractionStatusDbObject pendingDelete = await LoadTrackerAsync(pendingDeleteId);
        Assert.Null(pendingDelete.LeaseToken);
        Assert.Null(pendingDelete.LeaseExpireTime);

        SearchExtractionStatusDbObject pendingExtraction = await LoadTrackerAsync(
            pendingExtractionId
        );
        Assert.Equal(LeaseToken, pendingExtraction.LeaseToken);
        Assert.Equal(Timestamp, pendingExtraction.LeaseExpireTime);

        SearchExtractionStatusDbObject otherLease = await LoadTrackerAsync(otherLeaseId);
        Assert.Equal("other-lease-token", otherLease.LeaseToken);
        Assert.Equal(Timestamp, otherLease.LeaseExpireTime);
    }

    private async Task AssertDeletionWaitsForLeaseReleaseAsync(long trackerId)
    {
        SearchExtractionStatusDbObject queuedForDeletion = await LoadTrackerAsync(trackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, queuedForDeletion.ExtractionStatus);
        Assert.Equal(LeaseToken, queuedForDeletion.LeaseToken);
        Assert.Equal(Timestamp, queuedForDeletion.LeaseExpireTime);

        Assert.Empty(await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None));

        await ReleasePendingDeleteLeasesAsync(trackerId);

        Assert.Contains(
            trackerId,
            await _repository.GetRowsToDeleteAsync(10, 20, CancellationToken.None)
        );
    }

    private Task<int> ReleasePendingDeleteLeasesAsync(params long[] trackerIds)
    {
        return _repository.ReleaseLeasesForPendingDeleteAsync(
            [.. trackerIds],
            LeaseToken,
            CancellationToken.None
        );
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
            ConcurrencyTag = BookConcurrencyTag,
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
            ConcurrencyTag = RecipeConcurrencyTag,
            RecipeBookFk = bookId,
            UserTrashedTime = isDeleted ? Timestamp : null,
            UserPurgeAfter = isDeleted ? Timestamp : null,
            IsTrashed = isDeleted,
        };

        dbContext.Add(recipe);
        await dbContext.SaveChangesAsync();

        return recipe.Id;
    }

    private async Task<long> LoadBookOwnerIdAsync(long bookId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();

        return await dbContext
            .RecipeBooks.Where(book => book.Id == bookId)
            .Select(book => book.OwnerFk)
            .SingleAsync();
    }

    private async Task<long> AddTrackerAsync(
        long bookId,
        long? recipeId,
        SearchExportRowKind rowKind,
        SearchExtractionStatus status,
        string leaseToken = LeaseToken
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
            LeaseToken = leaseToken,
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
