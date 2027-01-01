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
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database.RecipesDomain;

public sealed class RecipesServiceTests : IAsyncLifetime
{
    private const long Timestamp = 1_700_000_000;

    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private IDbContextFactory<ApplicationDbContext> _dbFactory = null!;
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

        _recipesService = new RecipesService(
            _dbFactory,
            A.Fake<IClock>(),
            A.Fake<IConcurrencyTagProvider>(),
            A.Fake<IRecipeSearchExportStatusRepository>(),
            Options.Create(new TrashOptions())
        );
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task QueueRecipeDeleteAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        (long ownerId, _, long recipeId) = await SeedBookAndRecipeAsync();

        var deleteResult = await _recipesService.QueueRecipeDeleteAsync(
            recipeId,
            ownerId,
            "stale-tag",
            CancellationToken.None
        );

        ConflictResult deleteConflict = Assert.IsType<ConflictResult>(deleteResult.Result);
        Assert.Equal("recipe-tag", deleteConflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task UpdateRecipeAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        (long ownerId, _, long recipeId) = await SeedBookAndRecipeAsync();

        var updateResult = await _recipesService.UpdateRecipeAsync(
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
    }

    [Fact]
    public async Task ListRecipesAsync_IncludesRecipeConcurrencyTag()
    {
        (long ownerId, _, _) = await SeedBookAndRecipeAsync();

        var listResult = await _recipesService.ListRecipesAsync(
            ownerId,
            new ListRecipesArgs { ResultCount = 10, ResultOrder = RecordOrdering.ByIdIncreasing },
            CancellationToken.None
        );

        SuccessResult<List<RecipeListEntryDao>> success = Assert.IsType<
            SuccessResult<List<RecipeListEntryDao>>
        >(listResult.Result);
        RecipeListEntryDao entry = Assert.Single(success.Value);
        Assert.Equal("recipe-tag", entry.ConcurrencyTag);
    }

    [Fact]
    public async Task GetRecipeListEntryAsync_IncludesRecipeConcurrencyTag()
    {
        (long ownerId, _, long recipeId) = await SeedBookAndRecipeAsync();

        var entryResult = await _recipesService.GetRecipeListEntryAsync(
            recipeId,
            ownerId,
            CancellationToken.None
        );

        SuccessResult<RecipeListEntryDao> success = Assert.IsType<
            SuccessResult<RecipeListEntryDao>
        >(entryResult.Result);
        Assert.Equal("recipe-tag", success.Value.ConcurrencyTag);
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
