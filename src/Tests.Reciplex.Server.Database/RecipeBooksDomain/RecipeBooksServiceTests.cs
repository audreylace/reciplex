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

public sealed class RecipeBooksServiceTests : IAsyncLifetime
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

        _booksService = new RecipeBooksService(
            A.Fake<IClock>(),
            A.Fake<IConcurrencyTagProvider>(),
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
    public async Task QueueRecipeBookDeleteAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        (long ownerId, long bookId) = await SeedBookAsync();

        var deleteBookResult = await _booksService.QueueRecipeBookIntoTrashAsync(
            bookId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );

        ConflictResult deleteBookConflict = Assert.IsType<ConflictResult>(deleteBookResult.Result);
        Assert.Equal("book-tag", deleteBookConflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task UpdateRecipeBookAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        (long ownerId, long bookId) = await SeedBookAsync();

        var updateBookResult = await _booksService.UpdateRecipeBookAsync(
            bookId,
            ownerId,
            new UpdateRecipeBookArgs
            {
                Name = "Updated",
                ShortDescription = "",
                ConcurrencyTag = "stale-tag",
            },
            CancellationToken.None
        );

        ConflictResult updateBookConflict = Assert.IsType<ConflictResult>(updateBookResult.Result);
        Assert.Equal("book-tag", updateBookConflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task UpdateShareKeyAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        (long ownerId, long bookId) = await SeedBookAsync();

        var shareKeyResult = await _booksService.UpdateShareKeyAsync(
            bookId,
            ownerId,
            "stale-tag",
            BookShareKeyUpdateKind.Regenerate,
            CancellationToken.None
        );

        ConflictResult shareKeyConflict = Assert.IsType<ConflictResult>(shareKeyResult.Result);
        Assert.Equal("book-tag", shareKeyConflict.CurrentConcurrencyTag);
    }

    private async Task<(long OwnerId, long BookId)> SeedBookAsync()
    {
        await using ApplicationDbContext dbContext = await _dbFactory.CreateDbContextAsync();

        UserDbObject owner = new()
        {
            Subject = "subject",
            Authority = "authority",
            DisplayName = "Owner",
            ConcurrencyTag = "user-tag",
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
            Owner = owner,
        };
        dbContext.AddRange(owner, book);
        await dbContext.SaveChangesAsync();

        return (owner.Id, book.Id);
    }
}
