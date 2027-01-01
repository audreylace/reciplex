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

public sealed class SharingAccessTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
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
        A.CallTo(() => clock.GetCurrentInstant()).Returns(Instant.FromUnixTimeSeconds(Timestamp));
        IConcurrencyTagProvider tags = A.Fake<IConcurrencyTagProvider>();
        int tagCounter = 0;
        A.CallTo(() => tags.NextTag()).ReturnsLazily(() => $"tag-{++tagCounter}");

        _booksService = new RecipeBooksService(
            clock,
            tags,
            _dbFactory,
            A.Fake<IRecipeSearchExportStatusRepository>(),
            A.Fake<IUsersService>(),
            Options.Create(new TrashOptions())
        );
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetShareAccessStatusAsync_ApprovedEntry_ReturnsMayEditBook()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: true,
            mayEdit: true,
            reviewed: true
        );

        var result = await _booksService.GetShareAccessStatusAsync(
            bookId,
            collaboratorId,
            null,
            CancellationToken.None
        );

        var success = Assert.IsType<SuccessResult<RecipeBookAccessRequestStatus>>(result.Result);
        Assert.Equal(RequestAccessToRecipeBookStatus.Approved, success.Value.Status);
        Assert.True(success.Value.MayEditBook);
        Assert.Equal(bookId, success.Value.BookId);
        _ = ownerId;
    }

    [Fact]
    public async Task ListUsersWithShareAccess_Entries_ReturnsCreationOrderWithIdentity()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long firstUserId = await SeedUserAsync("First");
        long secondUserId = await SeedUserAsync("Second");
        long firstEntryId = await SeedAccessEntryAsync(
            bookId,
            firstUserId,
            mayView: false,
            mayEdit: false,
            reviewed: false
        );
        long secondEntryId = await SeedAccessEntryAsync(
            bookId,
            secondUserId,
            mayView: true,
            mayEdit: false,
            reviewed: true
        );

        var result = await _booksService.ListUsersWithShareAccess(
            bookId,
            ownerId,
            CancellationToken.None
        );

        var success = Assert.IsType<SuccessResult<List<RecipeBookUserPermissionsDao>>>(
            result.Result
        );
        Assert.Equal([firstUserId, secondUserId], success.Value.Select(entry => entry.UserId));
        Assert.Equal([firstEntryId, secondEntryId], success.Value.Select(entry => entry.Id));
        Assert.All(success.Value, entry => Assert.Equal(Timestamp, entry.Created));
        Assert.All(success.Value, entry => Assert.NotEmpty(entry.ConcurrencyTag));
    }

    [Fact]
    public async Task RequestShareAccessAsync_RepeatedRequest_ReturnsExistingEntry()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        _ = ownerId;

        var first = await _booksService.RequestShareAccessAsync(
            bookId,
            collaboratorId,
            "share-key",
            CancellationToken.None
        );
        var second = await _booksService.RequestShareAccessAsync(
            bookId,
            collaboratorId,
            "share-key",
            CancellationToken.None
        );

        var firstSuccess = Assert.IsType<SuccessResult<RecipeBookAccessRequestStatus>>(
            first.Result
        );
        var secondSuccess = Assert.IsType<SuccessResult<RecipeBookAccessRequestStatus>>(
            second.Result
        );
        Assert.Equal(RequestAccessToRecipeBookStatus.Pending, firstSuccess.Value.Status);
        Assert.Equal(RequestAccessToRecipeBookStatus.Pending, secondSuccess.Value.Status);
    }

    [Fact]
    public async Task WithdrawShareAccessAsync_ExistingPendingEntry_RemovesEntry()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: false,
            mayEdit: false,
            reviewed: false
        );
        _ = ownerId;

        var withdraw = await _booksService.WithdrawShareAccessAsync(
            bookId,
            collaboratorId,
            CancellationToken.None
        );
        var secondWithdraw = await _booksService.WithdrawShareAccessAsync(
            bookId,
            collaboratorId,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(withdraw.Result);
        Assert.IsType<NotFoundResult>(secondWithdraw.Result);
    }

    [Fact]
    public async Task ApproveShareAccessAsync_DeniedEntry_ReapprovesWithPermission()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: false,
            mayEdit: false,
            reviewed: true
        );

        var result = await _booksService.ApproveShareAccessAsync(
            bookId,
            ownerId,
            collaboratorId,
            mayEdit: true,
            CancellationToken.None
        );

        var success = Assert.IsType<SuccessResult<RecipeBookUserPermissionsDao>>(result.Result);
        Assert.True(success.Value.Reviewed);
        Assert.True(success.Value.MayViewBook);
        Assert.True(success.Value.MayEditBook);
        Assert.Equal("Collaborator", success.Value.UserDisplayName);
    }

    [Fact]
    public async Task DenyShareAccessAsync_PendingEntry_MarksDenied()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: false,
            mayEdit: false,
            reviewed: false
        );

        var result = await _booksService.DenyShareAccessAsync(
            bookId,
            ownerId,
            collaboratorId,
            CancellationToken.None
        );

        var success = Assert.IsType<SuccessResult<RecipeBookUserPermissionsDao>>(result.Result);
        Assert.True(success.Value.Reviewed);
        Assert.False(success.Value.MayViewBook);
        Assert.False(success.Value.MayEditBook);
    }

    [Fact]
    public async Task RevokeShareAccessAsync_ExistingApprovedEntry_RemovesEntry()
    {
        (long ownerId, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: true,
            mayEdit: true,
            reviewed: true
        );

        var revoke = await _booksService.RevokeShareAccessAsync(
            bookId,
            ownerId,
            collaboratorId,
            CancellationToken.None
        );
        var list = await _booksService.ListUsersWithShareAccess(
            bookId,
            ownerId,
            CancellationToken.None
        );

        Assert.IsType<EmptySuccessResult>(revoke.Result);
        var success = Assert.IsType<SuccessResult<List<RecipeBookUserPermissionsDao>>>(list.Result);
        Assert.Empty(success.Value);
    }

    [Fact]
    public async Task ApproveShareAccessAsync_SharedViewerWithoutManagePermission_ReturnsForbidden()
    {
        (_, long bookId) = await SeedBookAsync(shareKey: "share-key");
        long viewerId = await SeedUserAsync("Viewer");
        long collaboratorId = await SeedUserAsync("Collaborator");
        await SeedAccessEntryAsync(bookId, viewerId, mayView: true, mayEdit: false, reviewed: true);
        await SeedAccessEntryAsync(
            bookId,
            collaboratorId,
            mayView: false,
            mayEdit: false,
            reviewed: false
        );

        var result = await _booksService.ApproveShareAccessAsync(
            bookId,
            viewerId,
            collaboratorId,
            mayEdit: false,
            CancellationToken.None
        );

        Assert.IsType<ForbiddenResult>(result.Result);
    }

    private async Task<(long OwnerId, long BookId)> SeedBookAsync(string shareKey)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        UserDbObject owner = new()
        {
            Subject = "owner-subject",
            Authority = "authority",
            DisplayName = "Owner",
            ConcurrencyTag = "owner-tag",
            LastModified = Timestamp,
            Created = Timestamp,
        };
        RecipeBookDbObject book = new()
        {
            Name = "Book",
            ShortDescription = "",
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "book-tag",
            ShareKey = shareKey,
            Owner = owner,
        };
        dbContext.AddRange(owner, book);
        await dbContext.SaveChangesAsync();
        return (owner.Id, book.Id);
    }

    private async Task<long> SeedUserAsync(string displayName)
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        UserDbObject user = new()
        {
            Subject = displayName,
            Authority = "authority",
            DisplayName = displayName,
            ConcurrencyTag = $"{displayName}-tag",
            LastModified = Timestamp,
            Created = Timestamp,
        };
        dbContext.Add(user);
        await dbContext.SaveChangesAsync();
        return user.Id;
    }

    private async Task<long> SeedAccessEntryAsync(
        long bookId,
        long userId,
        bool mayView,
        bool mayEdit,
        bool reviewed
    )
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();
        AdditionalBookUserAccessDbObject entry = new()
        {
            RecipeBookFk = bookId,
            UserFk = userId,
            MayViewBook = mayView,
            MayEditBook = mayEdit,
            Reviewed = reviewed,
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "entry-tag",
        };
        dbContext.Add(entry);
        await dbContext.SaveChangesAsync();
        return entry.Id;
    }
}
