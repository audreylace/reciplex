using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;

namespace Tests.Reciplex.Server.Database.Migrations;

public sealed class DeletionReworkMigrationTests : IAsyncLifetime
{
    private const long LiveUserId = 1;
    private const long DeletedUserId = 2;
    private const long LiveBookId = 10;
    private const long DeletedBookId = 11;
    private const long LiveRecipeId = 100;
    private const long DeletedRecipeId = 101;
    private const long DeletedTime = 1_700_000_000;

    private SqliteConnection _connection = null!;
    private ApplicationDbContext _dbContext = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        _dbContext = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options
        );
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Migrate_LegacyDeletionColumns_RemapsDeletionState()
    {
        await SeedLegacyRowsAsync();

        List<UserDbObject> users = await _dbContext.Users.AsNoTracking().ToListAsync();
        Assert.False(users.Single(u => u.Id == LiveUserId).IsDeleted);
        UserDbObject deletedUser = users.Single(u => u.Id == DeletedUserId);
        Assert.True(deletedUser.IsDeleted);
        Assert.Equal(DeletedTime, deletedUser.DeletedTime);
        Assert.Equal(0, deletedUser.NextDeletePoll);
        Assert.Equal(0, deletedUser.NextDeletePollCounter);

        RecipeBookDbObject liveBook = await _dbContext.RecipeBooks.SingleAsync(b =>
            b.Id == LiveBookId
        );
        Assert.False(liveBook.IsDeleted);
        Assert.Null(liveBook.DeletedTime);
        RecipeBookDbObject deletedBook = await _dbContext.RecipeBooks.SingleAsync(b =>
            b.Id == DeletedBookId
        );
        Assert.True(deletedBook.IsDeleted);
        Assert.Equal(DeletedTime, deletedBook.DeletedTime);

        RecipeDbObject deletedRecipe = await _dbContext.Recipes.SingleAsync(r =>
            r.Id == DeletedRecipeId
        );
        Assert.True(deletedRecipe.IsDeleted);
        Assert.Equal(DeletedTime, deletedRecipe.DeletedTime);
        Assert.False((await _dbContext.Recipes.SingleAsync(r => r.Id == LiveRecipeId)).IsDeleted);
    }

    [Fact]
    public async Task Migrate_LegacyRecipesAndBooks_SeedsSearchTrackerRows()
    {
        await SeedLegacyRowsAsync();

        List<SearchExtractionStatusDbObject> trackers = await _dbContext
            .SearchExtractionTrackers.AsNoTracking()
            .ToListAsync();

        Assert.Equal(4, trackers.Count);

        SearchExtractionStatusDbObject liveRecipeTracker = trackers.Single(t =>
            t.RowKind == SearchExportRowKind.Recipe && t.RecipeFk == LiveRecipeId
        );
        Assert.Equal(SearchExtractionStatus.PendingExtraction, liveRecipeTracker.ExtractionStatus);
        Assert.Equal(LiveBookId, liveRecipeTracker.RecipeBookFk);

        SearchExtractionStatusDbObject deletedRecipeTracker = trackers.Single(t =>
            t.RowKind == SearchExportRowKind.Recipe && t.RecipeFk == DeletedRecipeId
        );
        Assert.Equal(SearchExtractionStatus.PendingDelete, deletedRecipeTracker.ExtractionStatus);

        SearchExtractionStatusDbObject liveBookTracker = trackers.Single(t =>
            t.RowKind == SearchExportRowKind.Book && t.RecipeBookFk == LiveBookId
        );
        Assert.Equal(SearchExtractionStatus.PendingExtraction, liveBookTracker.ExtractionStatus);
        Assert.Null(liveBookTracker.RecipeFk);

        SearchExtractionStatusDbObject deletedBookTracker = trackers.Single(t =>
            t.RowKind == SearchExportRowKind.Book && t.RecipeBookFk == DeletedBookId
        );
        Assert.Equal(SearchExtractionStatus.PendingDelete, deletedBookTracker.ExtractionStatus);
    }

    private async Task SeedLegacyRowsAsync()
    {
        IMigrator migrator = _dbContext.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialCreate");

        await _dbContext.Database.ExecuteSqlRawAsync(
            $"""
            INSERT INTO "Users"
                ("Id", "DisplayName", "ConcurrencyTag", "Subject", "Authority", "Deleted", "LastModified", "Created")
            VALUES
                ({LiveUserId}, 'live', 'tag', 'subject-live', 'authority', NULL, 0, 0),
                ({DeletedUserId}, 'deleted', 'tag', 'subject-deleted', 'authority', {DeletedTime}, 0, 0);

            INSERT INTO "RecipeBooks"
                ("Id", "Name", "ShortDescription", "LastModified", "Created", "ConcurrencyTag", "OwnerFk", "ShareKey", "Deleted")
            VALUES
                ({LiveBookId}, 'live book', '', 0, 0, 'tag', {LiveUserId}, '', NULL),
                ({DeletedBookId}, 'deleted book', '', 0, 0, 'tag', {DeletedUserId}, '', {DeletedTime});

            INSERT INTO "Recipes"
                ("Id", "Name", "ShortDescription", "Details", "LastModified", "Created", "ConcurrencyTag", "RecipeBookFk", "Deleted")
            VALUES
                ({LiveRecipeId}, 'live recipe', '', '', 0, 0, 'tag', {LiveBookId}, NULL),
                ({DeletedRecipeId}, 'deleted recipe', '', '', 0, 0, 'tag', {DeletedBookId}, {DeletedTime});
            """
        );

        await migrator.MigrateAsync();
    }
}
