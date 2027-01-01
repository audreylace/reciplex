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
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database.RecipeBooksDomain;

public sealed class RecipeBookTrashServiceTests : IAsyncLifetime
{
    private const long Now = 1_700_000_000;
    private const string BookTag = "book-tag";
    private const string RecipeTag = "recipe-tag";
    private const string NewTag = "new-tag";

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
    private IRecipeSearchExportStatusRepository _statusRepository = null!;
    private RecipeBooksService _booksService = null!;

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

        _booksService = new RecipeBooksService(
            clock,
            tags,
            _dbFactory,
            _statusRepository,
            A.Fake<IUsersService>(),
            Options.Create(new TrashOptions { Retention = TimeSpan.FromDays(3) })
        );
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task QueueRecipeBookDeleteAsync_ActiveBook_TrashesBookAndPropagatesToRecipesAndTrackers()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);
        long activeRecipeId = await AddRecipeAsync(bookId);
        long individuallyTrashedRecipeId = await AddRecipeAsync(
            bookId,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 500,
            isTrashed: true
        );
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted,
            leaseToken: "book-lease",
            leaseExpireTime: Now + 50,
            retryCount: 3
        );
        long activeTrackerId = await AddTrackerAsync(
            bookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Extracted,
            leaseToken: "recipe-lease",
            leaseExpireTime: Now + 60,
            retryCount: 4
        );
        long trashedTrackerId = await AddTrackerAsync(
            bookId,
            individuallyTrashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );

        var result = await _booksService.QueueRecipeBookIntoTrashAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.Equal(Now, book.TrashedTime);
        Assert.Equal(Now + (long)TimeSpan.FromDays(3).TotalSeconds, book.PurgeAfter);
        Assert.Equal(0, book.NextDeletePoll);
        Assert.Equal(0, book.NextDeletePollCounter);
        Assert.Equal(Now, book.LastModified);
        Assert.Equal(NewTag, book.ConcurrencyTag);

        RecipeDbObject activeRecipe = await LoadRecipeAsync(activeRecipeId);
        Assert.Equal(Now, activeRecipe.BookTrashedTime);
        Assert.True(activeRecipe.IsTrashed);
        Assert.Null(activeRecipe.UserTrashedTime);
        Assert.Equal(Now, activeRecipe.LastModified);
        Assert.Equal(NewTag, activeRecipe.ConcurrencyTag);

        RecipeDbObject trashedRecipe = await LoadRecipeAsync(individuallyTrashedRecipeId);
        Assert.Equal(Now, trashedRecipe.BookTrashedTime);
        Assert.Equal(Now - 100, trashedRecipe.UserTrashedTime);
        Assert.Equal(Now + 500, trashedRecipe.UserPurgeAfter);
        Assert.True(trashedRecipe.IsTrashed);
        Assert.Equal(NewTag, trashedRecipe.ConcurrencyTag);

        SearchExtractionStatusDbObject bookTracker = await LoadTrackerAsync(bookTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, bookTracker.ExtractionStatus);
        Assert.Equal("book-lease", bookTracker.LeaseToken);
        Assert.Equal(Now + 50, bookTracker.LeaseExpireTime);
        Assert.Equal(0, bookTracker.RetryCount);
        Assert.Null(bookTracker.NextRetryTime);

        SearchExtractionStatusDbObject activeTracker = await LoadTrackerAsync(activeTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingDelete, activeTracker.ExtractionStatus);
        Assert.Equal("recipe-lease", activeTracker.LeaseToken);
        Assert.Equal(Now + 60, activeTracker.LeaseExpireTime);

        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(trashedTrackerId)).ExtractionStatus
        );
        A.CallTo(() => _statusRepository.SignalDeletionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_TrashedBook_RestoresBookAndActiveRecipesOnly()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now + 500);
        long activeRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 500,
            isTrashed: true
        );
        long individuallyTrashedRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 500,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 500,
            isTrashed: true
        );
        long bookTrackerId = await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete,
            leaseToken: "book-lease",
            leaseExpireTime: Now + 50,
            retryCount: 5,
            nextRetryTime: Now + 10
        );
        long activeTrackerId = await AddTrackerAsync(
            bookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingDelete,
            leaseToken: "recipe-lease",
            leaseExpireTime: Now + 60,
            retryCount: 6,
            nextRetryTime: Now + 20
        );
        long trashedTrackerId = await AddTrackerAsync(
            bookId,
            individuallyTrashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.Null(book.TrashedTime);
        Assert.Null(book.PurgeAfter);
        Assert.Equal(0, book.NextDeletePoll);
        Assert.Equal(0, book.NextDeletePollCounter);
        Assert.Equal(NewTag, book.ConcurrencyTag);
        Assert.Equal(Now, book.LastModified);

        RecipeDbObject activeRecipe = await LoadRecipeAsync(activeRecipeId);
        Assert.Null(activeRecipe.BookTrashedTime);
        Assert.False(activeRecipe.IsTrashed);
        Assert.Equal(NewTag, activeRecipe.ConcurrencyTag);

        RecipeDbObject trashedRecipe = await LoadRecipeAsync(individuallyTrashedRecipeId);
        Assert.Null(trashedRecipe.BookTrashedTime);
        Assert.Equal(Now - 100, trashedRecipe.UserTrashedTime);
        Assert.Equal(Now + 500, trashedRecipe.UserPurgeAfter);
        Assert.True(trashedRecipe.IsTrashed);
        Assert.Equal(NewTag, trashedRecipe.ConcurrencyTag);

        SearchExtractionStatusDbObject bookTracker = await LoadTrackerAsync(bookTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingExtraction, bookTracker.ExtractionStatus);
        Assert.Equal("book-lease", bookTracker.LeaseToken);
        Assert.Equal(Now + 50, bookTracker.LeaseExpireTime);
        Assert.Equal(0, bookTracker.RetryCount);
        Assert.Null(bookTracker.NextRetryTime);

        SearchExtractionStatusDbObject activeTracker = await LoadTrackerAsync(activeTrackerId);
        Assert.Equal(SearchExtractionStatus.PendingExtraction, activeTracker.ExtractionStatus);
        Assert.Equal("recipe-lease", activeTracker.LeaseToken);
        Assert.Equal(Now + 60, activeTracker.LeaseExpireTime);
        Assert.Equal(0, activeTracker.RetryCount);
        Assert.Null(activeTracker.NextRetryTime);

        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(trashedTrackerId)).ExtractionStatus
        );
        A.CallTo(() => _statusRepository.SignalExtractionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_MissingTrackers_CreatesActiveExtractionTrackersOnly()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now + 500);
        long activeRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 500,
            isTrashed: true
        );
        long individuallyTrashedRecipeId = await AddRecipeAsync(
            bookId,
            bookTrashedTime: Now - 500,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 500,
            isTrashed: true
        );
        long individuallyTrashedTrackerId = await AddTrackerAsync(
            bookId,
            individuallyTrashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.Deleted
        );

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        Assert.True(
            await dbContext.SearchExtractionTrackers.AnyAsync(row =>
                row.RecipeBookFk == bookId
                && row.RowKind == SearchExportRowKind.Book
                && row.ExtractionStatus == SearchExtractionStatus.PendingExtraction
            )
        );
        Assert.True(
            await dbContext.SearchExtractionTrackers.AnyAsync(row =>
                row.RecipeFk == activeRecipeId
                && row.ExtractionStatus == SearchExtractionStatus.PendingExtraction
            )
        );
        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(individuallyTrashedTrackerId)).ExtractionStatus
        );
    }

    [Fact]
    public async Task ClearBookDeletionBackoffAsync_TrashedBooks_ClearsPollDelay()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now - 1,
            nextDeletePoll: Now + 1000,
            nextDeletePollCounter: 5
        );

        int updated = await _booksService.ClearBookDeletionBackoffAsync(CancellationToken.None);

        Assert.Equal(1, updated);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.Equal(0, book.NextDeletePoll);
        Assert.Equal(0, book.NextDeletePollCounter);
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_AfterRetentionExpired_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now - 1);
        await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.PendingDelete
        );

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.NotNull(book.TrashedTime);
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_SharedEditor_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now + 500);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            editorId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_ActiveBook_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task RestoreRecipeBookAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now + 500);

        var result = await _booksService.RestoreRecipeBookAsync(
            bookId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );

        ConflictResult conflict = Assert.IsType<ConflictResult>(result.Result);
        Assert.Equal(BookTag, conflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeBookAsync_TrashedBook_SchedulesImmediatePurge()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now + 5000,
            nextDeletePoll: Now + 100,
            nextDeletePollCounter: 4
        );

        var result = await _booksService.QueuePermanentlyDeleteRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.Equal(Now - 500, book.TrashedTime);
        Assert.Equal(Now, book.PurgeAfter);
        Assert.Equal(0, book.NextDeletePoll);
        Assert.Equal(0, book.NextDeletePollCounter);
        Assert.Equal(NewTag, book.ConcurrencyTag);
        Assert.Equal(Now, book.LastModified);
        A.CallTo(() => _statusRepository.SignalDeletionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeBookAsync_SharedEditor_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long editorId = await AddUserAsync("Editor");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        await AddAccessEntryAsync(bookId, editorId, mayView: true, mayEdit: true, reviewed: true);

        var result = await _booksService.QueuePermanentlyDeleteRecipeBookAsync(
            bookId,
            editorId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task PermanentlyDeleteRecipeBookAsync_ActiveBook_ReturnsNotFound()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);

        var result = await _booksService.QueuePermanentlyDeleteRecipeBookAsync(
            bookId,
            ownerId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task QueueAllRecipesBooksOwnedByUserForDeletionAsync_MixedBooks_ForcesImmediatePurgeForOwnedBooks()
    {
        long ownerId = await AddUserAsync("Owner");
        long otherOwnerId = await AddUserAsync("Other");
        long activeBookId = await AddBookAsync(ownerId);
        long activeRecipeId = await AddRecipeAsync(activeBookId);
        long activeBookTrackerId = await AddTrackerAsync(
            activeBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Extracted,
            leaseToken: "book-lease",
            leaseExpireTime: Now + 50
        );
        long activeRecipeTrackerId = await AddTrackerAsync(
            activeBookId,
            activeRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction
        );

        long trashedBookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now + 5000
        );
        long trashedRecipeId = await AddRecipeAsync(
            trashedBookId,
            bookTrashedTime: Now - 500,
            userTrashedTime: Now - 100,
            userPurgeAfter: Now + 1000,
            isTrashed: true
        );
        long deletedTrackerId = await AddTrackerAsync(
            trashedBookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted
        );
        long pendingRecipeTrackerId = await AddTrackerAsync(
            trashedBookId,
            trashedRecipeId,
            SearchExportRowKind.Recipe,
            SearchExtractionStatus.PendingExtraction
        );

        long otherBookId = await AddBookAsync(otherOwnerId);

        int count = await _booksService.QueueAllRecipesBooksOwnedByUserForDeletionAsync(
            ownerId,
            CancellationToken.None
        );

        Assert.Equal(2, count);

        RecipeBookDbObject activeBook = await LoadBookAsync(activeBookId);
        Assert.Equal(Now, activeBook.TrashedTime);
        Assert.Equal(Now, activeBook.PurgeAfter);
        Assert.Equal(NewTag, activeBook.ConcurrencyTag);
        Assert.Equal(Now, activeBook.LastModified);

        RecipeDbObject activeRecipe = await LoadRecipeAsync(activeRecipeId);
        Assert.Equal(Now, activeRecipe.BookTrashedTime);
        Assert.True(activeRecipe.IsTrashed);
        Assert.Equal(NewTag, activeRecipe.ConcurrencyTag);

        RecipeBookDbObject trashedBook = await LoadBookAsync(trashedBookId);
        Assert.Equal(Now - 500, trashedBook.TrashedTime);
        Assert.Equal(Now, trashedBook.PurgeAfter);
        Assert.Equal(NewTag, trashedBook.ConcurrencyTag);

        RecipeDbObject trashedRecipe = await LoadRecipeAsync(trashedRecipeId);
        Assert.Equal(Now - 500, trashedRecipe.BookTrashedTime);
        Assert.Equal(Now - 100, trashedRecipe.UserTrashedTime);
        Assert.Equal(Now + 1000, trashedRecipe.UserPurgeAfter);

        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            (await LoadTrackerAsync(activeBookTrackerId)).ExtractionStatus
        );
        Assert.Equal("book-lease", (await LoadTrackerAsync(activeBookTrackerId)).LeaseToken);
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            (await LoadTrackerAsync(activeRecipeTrackerId)).ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.Deleted,
            (await LoadTrackerAsync(deletedTrackerId)).ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            (await LoadTrackerAsync(pendingRecipeTrackerId)).ExtractionStatus
        );

        RecipeBookDbObject otherBook = await LoadBookAsync(otherBookId);
        Assert.Null(otherBook.TrashedTime);
        Assert.Null(otherBook.PurgeAfter);
        Assert.Equal(BookTag, otherBook.ConcurrencyTag);
        A.CallTo(() => _statusRepository.SignalDeletionWork()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GetNextBookQueuedForDeletionAsync_MixedBooks_ReturnsFirstDueTrashedBook()
    {
        long ownerId = await AddUserAsync("Owner");
        long activeBookId = await AddBookAsync(ownerId);
        long trashedFutureBookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now + 100
        );
        long trashedBackoffBookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now - 100,
            nextDeletePoll: Now + 100
        );
        long dueBookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now - 50);
        await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now - 10);

        var result = await _booksService.GetNextBookQueuedForDeletionAsync(CancellationToken.None);

        SuccessResult<RecipeBookDeletionQueueEntry> success = Assert.IsType<
            SuccessResult<RecipeBookDeletionQueueEntry>
        >(result.Result);
        Assert.Equal(dueBookId, success.Value.Id);
        Assert.Equal(BookTag, success.Value.ConcurrencyTag);
        _ = activeBookId;
        _ = trashedFutureBookId;
        _ = trashedBackoffBookId;
    }

    [Fact]
    public async Task RequeueRecipesBooksForDeletionAsync_TrashedBook_IncrementsBackoff()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(
            ownerId,
            trashedTime: Now - 500,
            purgeAfter: Now - 100,
            nextDeletePollCounter: 2
        );

        var result = await _booksService.RequeueRecipesBooksForDeletionAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        RecipeBookDbObject book = await LoadBookAsync(bookId);
        Assert.Equal(Now + 4, book.NextDeletePoll);
        Assert.Equal(3, book.NextDeletePollCounter);
        Assert.Equal(NewTag, book.ConcurrencyTag);
        Assert.Equal(Now, book.LastModified);
    }

    [Fact]
    public async Task RequeueRecipesBooksForDeletionAsync_ActiveBook_ReturnsConflict()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);

        var result = await _booksService.RequeueRecipesBooksForDeletionAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<ConflictResult>(result.Result);
    }

    [Fact]
    public async Task PurgeRecipeBookAsync_ReadyTrashedBook_RemovesBookAndAccess()
    {
        long ownerId = await AddUserAsync("Owner");
        long otherUserId = await AddUserAsync("Other");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500, purgeAfter: Now - 1);
        await AddAccessEntryAsync(
            bookId,
            otherUserId,
            mayView: true,
            mayEdit: false,
            reviewed: true
        );
        var result = await _booksService.PurgeRecipeBookAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(result.Result);
        Assert.Null(await FindBookAsync(bookId));
        Assert.False(await AnyAccessEntriesAsync(bookId));
    }

    [Fact]
    public async Task PurgeRecipeBookAsync_RecipeStillPresent_ReturnsConflict()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        await AddRecipeAsync(bookId, bookTrashedTime: Now - 500, isTrashed: true);

        var result = await _booksService.PurgeRecipeBookAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<ConflictResult>(result.Result);
        Assert.NotNull(await FindBookAsync(bookId));
    }

    [Fact]
    public async Task PurgeRecipeBookAsync_AnyTrackerPresent_ReturnsConflict()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);
        await AddTrackerAsync(
            bookId,
            null,
            SearchExportRowKind.Book,
            SearchExtractionStatus.Deleted
        );

        var result = await _booksService.PurgeRecipeBookAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<ConflictResult>(result.Result);
        Assert.NotNull(await FindBookAsync(bookId));
    }

    [Fact]
    public async Task PurgeRecipeBookAsync_ActiveBook_ReturnsConflict()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId);

        var result = await _booksService.PurgeRecipeBookAsync(
            bookId,
            BookTag,
            CancellationToken.None
        );

        Assert.IsType<ConflictResult>(result.Result);
    }

    [Fact]
    public async Task PurgeRecipeBookAsync_StaleConcurrencyTag_ReturnsConflict()
    {
        long ownerId = await AddUserAsync("Owner");
        long bookId = await AddBookAsync(ownerId, trashedTime: Now - 500);

        var result = await _booksService.PurgeRecipeBookAsync(
            bookId,
            "stale-tag",
            CancellationToken.None
        );

        Assert.IsType<ConflictResult>(result.Result);
    }

    [Fact]
    public async Task ListTrashedRecipeBooksAsync_MixedBooks_ReturnsOwnedTrashedBooksWithCounts()
    {
        long ownerId = await AddUserAsync("Owner");
        long otherId = await AddUserAsync("Other");
        await AddBookAsync(ownerId);
        long firstTrashedBookId = await AddBookAsync(
            ownerId,
            trashedTime: Now + 10,
            purgeAfter: Now + 100,
            concurrencyTag: "trashed-1"
        );
        await AddRecipeAsync(firstTrashedBookId, bookTrashedTime: Now + 10, isTrashed: true);
        await AddRecipeAsync(
            firstTrashedBookId,
            bookTrashedTime: Now + 10,
            userTrashedTime: Now + 20,
            userPurgeAfter: Now + 200,
            isTrashed: true
        );
        long secondTrashedBookId = await AddBookAsync(
            ownerId,
            trashedTime: Now + 20,
            purgeAfter: Now + 200,
            concurrencyTag: "trashed-2"
        );
        await AddBookAsync(otherId, trashedTime: Now + 30, purgeAfter: Now + 300);

        var result = await _booksService.ListTrashedRecipeBooksAsync(
            ownerId,
            new ListRecipeBooksArgs
            {
                ResultCount = 10,
                ResultOrder = RecordOrdering.ByIdIncreasing,
            },
            CancellationToken.None
        );

        SuccessResult<List<TrashedRecipeBookDao>> success = Assert.IsType<
            SuccessResult<List<TrashedRecipeBookDao>>
        >(result.Result);
        Assert.Equal(
            [firstTrashedBookId, secondTrashedBookId],
            success.Value.Select(b => b.Book.Id)
        );

        TrashedRecipeBookDao first = success.Value[0];
        Assert.Equal("Book", first.Book.Name);
        Assert.Equal("", first.Book.ShortDescription);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 10), first.TrashedTime);
        Assert.Equal(Instant.FromUnixTimeSeconds(Now + 100), first.PurgeAfter);
        Assert.Equal(2, first.RecipeCount);
        Assert.Equal("trashed-1", first.ConcurrencyTag);

        TrashedRecipeBookDao second = success.Value[1];
        Assert.Equal(0, second.RecipeCount);
        Assert.Equal("trashed-2", second.ConcurrencyTag);
    }

    [Fact]
    public async Task ListTrashedRecipeBooksAsync_Paging_AppliesCursorAndOrder()
    {
        long ownerId = await AddUserAsync("Owner");
        long firstId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now);
        long secondId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now);
        long thirdId = await AddBookAsync(ownerId, trashedTime: Now, purgeAfter: Now);

        var firstPage = await _booksService.ListTrashedRecipeBooksAsync(
            ownerId,
            new ListRecipeBooksArgs
            {
                ResultCount = 2,
                ResultOrder = RecordOrdering.ByIdIncreasing,
            },
            CancellationToken.None
        );
        var secondPage = await _booksService.ListTrashedRecipeBooksAsync(
            ownerId,
            new ListRecipeBooksArgs
            {
                AfterBookKey = secondId,
                ResultCount = 2,
                ResultOrder = RecordOrdering.ByIdIncreasing,
            },
            CancellationToken.None
        );
        var decreasingPage = await _booksService.ListTrashedRecipeBooksAsync(
            ownerId,
            new ListRecipeBooksArgs
            {
                BeforeBookKey = thirdId,
                ResultCount = 2,
                ResultOrder = RecordOrdering.ByIdDecreasing,
            },
            CancellationToken.None
        );

        Assert.Equal(
            [firstId, secondId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeBookDao>>>(firstPage.Result)
                .Value.Select(b => b.Book.Id)
        );
        Assert.Equal(
            [thirdId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeBookDao>>>(secondPage.Result)
                .Value.Select(b => b.Book.Id)
        );
        Assert.Equal(
            [secondId, firstId],
            Assert
                .IsType<SuccessResult<List<TrashedRecipeBookDao>>>(decreasingPage.Result)
                .Value.Select(b => b.Book.Id)
        );
    }

    [Fact]
    public async Task ListTrashedRecipeBooksAsync_NegativeCursor_ReturnsValidationFailure()
    {
        long ownerId = await AddUserAsync("Owner");

        var result = await _booksService.ListTrashedRecipeBooksAsync(
            ownerId,
            new ListRecipeBooksArgs { AfterBookKey = -1, ResultCount = 10 },
            CancellationToken.None
        );

        ValidationFailureResult failure = Assert.IsType<ValidationFailureResult>(result.Result);
        Assert.Contains("AfterBookKey", failure.Errors.Keys);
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
        long? purgeAfter = null,
        long nextDeletePoll = 0,
        long nextDeletePollCounter = 0,
        string concurrencyTag = BookTag
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        RecipeBookDbObject book = new()
        {
            Name = "Book",
            ShortDescription = "",
            LastModified = Now,
            Created = Now,
            ConcurrencyTag = concurrencyTag,
            OwnerFk = ownerId,
            TrashedTime = trashedTime,
            PurgeAfter = purgeAfter,
            NextDeletePoll = nextDeletePoll,
            NextDeletePollCounter = nextDeletePollCounter,
        };
        dbContext.Add(book);
        await dbContext.SaveChangesAsync();
        return book.Id;
    }

    private async Task<long> AddRecipeAsync(
        long bookId,
        long? bookTrashedTime = null,
        long? userTrashedTime = null,
        long? userPurgeAfter = null,
        bool isTrashed = false
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        RecipeDbObject recipe = new()
        {
            Name = "Recipe",
            ShortDescription = "",
            Details = "",
            LastModified = Now,
            Created = Now,
            ConcurrencyTag = RecipeTag,
            RecipeBookFk = bookId,
            BookTrashedTime = bookTrashedTime,
            UserTrashedTime = userTrashedTime,
            UserPurgeAfter = userPurgeAfter,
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

    private async Task<RecipeBookDbObject> LoadBookAsync(long bookId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.RecipeBooks.AsNoTracking().SingleAsync(b => b.Id == bookId);
    }

    private async Task<RecipeBookDbObject?> FindBookAsync(long bookId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.RecipeBooks.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookId);
    }

    private async Task<RecipeDbObject> LoadRecipeAsync(long recipeId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.Recipes.AsNoTracking().SingleAsync(r => r.Id == recipeId);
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

    private async Task<bool> AnyAccessEntriesAsync(long bookId)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        return await dbContext.RecipeBookAccessEntries.AnyAsync(a => a.RecipeBookFk == bookId);
    }
}
