using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database;

public sealed class RecipesServiceTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;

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
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task ConflictResultsReturnCurrentConcurrencyTag()
    {
        (long ownerId, long bookId, long recipeId) = await SeedBookAndRecipeAsync();

        RecipesService recipesService = new(
            _dbFactory,
            A.Fake<IClock>(),
            A.Fake<IConcurrencyTagProvider>(),
            A.Fake<IRecipeSearchExportStatusRepository>()
        );

        var deleteResult = await recipesService.QueueRecipeDeleteAsync(
            recipeId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );
        ConflictResult deleteConflict = Assert.IsType<ConflictResult>(deleteResult.Result);
        Assert.Equal("recipe-tag", deleteConflict.CurrentConcurrencyTag);

        var updateResult = await recipesService.UpdateRecipeAsync(
            recipeId,
            ownerId,
            "stale-tag",
            new UpdateRecipeArgs
            {
                Name = "Updated",
                ShortDescription = "",
                Details = "",
            },
            CancellationToken.None
        );
        ConflictResult updateConflict = Assert.IsType<ConflictResult>(updateResult.Result);
        Assert.Equal("recipe-tag", updateConflict.CurrentConcurrencyTag);

        RecipeBooksService booksService = new(
            A.Fake<IClock>(),
            A.Fake<IConcurrencyTagProvider>(),
            _dbFactory,
            A.Fake<IRecipeSearchExportStatusRepository>(),
            A.Fake<IUsersService>()
        );

        var deleteBookResult = await booksService.QueueRecipeBookDeleteAsync(
            bookId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );
        ConflictResult deleteBookConflict = Assert.IsType<ConflictResult>(deleteBookResult.Result);
        Assert.Equal("book-tag", deleteBookConflict.CurrentConcurrencyTag);

        var updateBookResult = await booksService.UpdateRecipeBookAsync(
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

        var shareKeyResult = await booksService.UpdateShareKeyAsync(
            bookId,
            ownerId,
            "stale-tag",
            BookShareKeyUpdateKind.Regenerate,
            CancellationToken.None
        );
        ConflictResult shareKeyConflict = Assert.IsType<ConflictResult>(shareKeyResult.Result);
        Assert.Equal("book-tag", shareKeyConflict.CurrentConcurrencyTag);
    }

    private async Task<(long OwnerId, long BookId, long RecipeId)> SeedBookAndRecipeAsync()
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

        RecipeDbObject recipe = new()
        {
            Name = "Recipe",
            ShortDescription = "",
            Details = "",
            LastModified = Timestamp,
            Created = Timestamp,
            ConcurrencyTag = "recipe-tag",
            RecipeBookFk = book.Id,
        };
        dbContext.Add(recipe);
        await dbContext.SaveChangesAsync();

        return (owner.Id, book.Id, recipe.Id);
    }
}
