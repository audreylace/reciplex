using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;

namespace Tests.Reciplex.Server.Database.Migrations;

public sealed class TrashCanMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261212233354_DeletionReworkAndSearchTracker";
    private const long LiveUserId = 1;
    private const long DeletedUserId = 2;
    private const long LiveBookId = 10;
    private const long DeletedBookId = 11;
    private const long LiveRecipeId = 100;
    private const long IndividuallyDeletedRecipeId = 101;
    private const long BookTrashedRecipeId = 102;
    private const long BookTrashedDeletedRecipeId = 103;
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
    public async Task Migrate_LegacyDeletionState_RemapsToTrashColumnsAndTrackers()
    {
        long beforeMigration = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await SeedLegacyRowsAsync();

        List<UserDbObject> users = await _dbContext.Users.AsNoTracking().ToListAsync();
        Assert.False(users.Single(u => u.Id == LiveUserId).IsDeleted);
        UserDbObject deletedUser = users.Single(u => u.Id == DeletedUserId);
        Assert.True(deletedUser.IsDeleted);
        Assert.Equal(DeletedTime, deletedUser.DeletedTime);

        RecipeBookDbObject liveBook = await _dbContext
            .RecipeBooks.AsNoTracking()
            .SingleAsync(b => b.Id == LiveBookId);
        Assert.Null(liveBook.TrashedTime);
        Assert.Null(liveBook.PurgeAfter);
        RecipeBookDbObject deletedBook = await _dbContext
            .RecipeBooks.AsNoTracking()
            .SingleAsync(b => b.Id == DeletedBookId);
        Assert.Equal(DeletedTime, deletedBook.TrashedTime);
        Assert.NotNull(deletedBook.PurgeAfter);
        Assert.InRange(deletedBook.PurgeAfter!.Value, beforeMigration, beforeMigration + 10);
        Assert.Equal(0, deletedBook.NextDeletePoll);
        Assert.Equal(0, deletedBook.NextDeletePollCounter);

        RecipeDbObject liveRecipe = await _dbContext
            .Recipes.AsNoTracking()
            .SingleAsync(r => r.Id == LiveRecipeId);
        Assert.False(liveRecipe.IsTrashed);
        Assert.Null(liveRecipe.UserTrashedTime);
        Assert.Null(liveRecipe.UserPurgeAfter);
        Assert.Null(liveRecipe.BookTrashedTime);

        RecipeDbObject individuallyDeleted = await _dbContext
            .Recipes.AsNoTracking()
            .SingleAsync(r => r.Id == IndividuallyDeletedRecipeId);
        Assert.True(individuallyDeleted.IsTrashed);
        Assert.Equal(DeletedTime, individuallyDeleted.UserTrashedTime);
        Assert.NotNull(individuallyDeleted.UserPurgeAfter);
        Assert.InRange(
            individuallyDeleted.UserPurgeAfter!.Value,
            beforeMigration,
            beforeMigration + 10
        );
        Assert.Null(individuallyDeleted.BookTrashedTime);

        RecipeDbObject bookTrashed = await _dbContext
            .Recipes.AsNoTracking()
            .SingleAsync(r => r.Id == BookTrashedRecipeId);
        Assert.True(bookTrashed.IsTrashed);
        Assert.Null(bookTrashed.UserTrashedTime);
        Assert.Null(bookTrashed.UserPurgeAfter);
        Assert.Equal(DeletedTime, bookTrashed.BookTrashedTime);

        RecipeDbObject bookTrashedDeleted = await _dbContext
            .Recipes.AsNoTracking()
            .SingleAsync(r => r.Id == BookTrashedDeletedRecipeId);
        Assert.True(bookTrashedDeleted.IsTrashed);
        Assert.Null(bookTrashedDeleted.UserTrashedTime);
        Assert.Null(bookTrashedDeleted.UserPurgeAfter);
        Assert.Equal(DeletedTime, bookTrashedDeleted.BookTrashedTime);

        List<SearchExtractionStatusDbObject> trackers = await _dbContext
            .SearchExtractionTrackers.AsNoTracking()
            .ToListAsync();
        Assert.Equal(6, trackers.Count);

        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            trackers
                .Single(t => t.RowKind == SearchExportRowKind.Recipe && t.RecipeFk == LiveRecipeId)
                .ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.Deleted,
            trackers
                .Single(t =>
                    t.RowKind == SearchExportRowKind.Recipe
                    && t.RecipeFk == IndividuallyDeletedRecipeId
                )
                .ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            trackers
                .Single(t =>
                    t.RowKind == SearchExportRowKind.Recipe && t.RecipeFk == BookTrashedRecipeId
                )
                .ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingDelete,
            trackers
                .Single(t =>
                    t.RowKind == SearchExportRowKind.Recipe
                    && t.RecipeFk == BookTrashedDeletedRecipeId
                )
                .ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.PendingExtraction,
            trackers
                .Single(t => t.RowKind == SearchExportRowKind.Book && t.RecipeBookFk == LiveBookId)
                .ExtractionStatus
        );
        Assert.Equal(
            SearchExtractionStatus.Deleted,
            trackers
                .Single(t =>
                    t.RowKind == SearchExportRowKind.Book && t.RecipeBookFk == DeletedBookId
                )
                .ExtractionStatus
        );
    }

    [Fact]
    public async Task Migrate_LegacyRows_CreatesTrashIndexesAndEnforcesCheckConstraint()
    {
        await SeedLegacyRowsAsync();

        List<string> indexes = await LoadIndexNamesAsync();
        Assert.Contains("IX_Recipes_RecipeBookFk_IsTrashed", indexes);
        Assert.Contains("IX_Recipes_UserPurgeAfter", indexes);
        Assert.Contains("IX_Recipes_UserTrashedTime_Id", indexes);
        Assert.Contains("IX_RecipeBooks_OwnerFk_Trashed", indexes);
        Assert.Contains("IX_RecipeBooks_PurgeAfter", indexes);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(() =>
            _dbContext.Database.ExecuteSqlRawAsync(
                $"""UPDATE "Recipes" SET "IsTrashed" = 1 WHERE "Id" = {LiveRecipeId};"""
            )
        );
        Assert.Contains("CK_Recipes_IsTrashed", exception.Message);
    }

    [Fact]
    public async Task Migrate_LatestDatabase_CanMigrateDownAndBackUp()
    {
        await SeedLegacyRowsAsync();

        IMigrator migrator = _dbContext.Database.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        List<string> downgradedRecipeColumns = await LoadColumnsAsync("Recipes");
        Assert.Contains("IsDeleted", downgradedRecipeColumns);
        Assert.Contains("DeletedTime", downgradedRecipeColumns);
        Assert.DoesNotContain("IsTrashed", downgradedRecipeColumns);
        List<string> downgradedBookColumns = await LoadColumnsAsync("RecipeBooks");
        Assert.Contains("IsDeleted", downgradedBookColumns);
        Assert.Contains("DeletedTime", downgradedBookColumns);

        await migrator.MigrateAsync();

        List<string> upgradedRecipeColumns = await LoadColumnsAsync("Recipes");
        Assert.Contains("IsTrashed", upgradedRecipeColumns);
        Assert.Contains("UserTrashedTime", upgradedRecipeColumns);
        Assert.DoesNotContain("IsDeleted", upgradedRecipeColumns);
        List<string> indexes = await LoadIndexNamesAsync();
        Assert.Contains("IX_Recipes_UserPurgeAfter", indexes);
    }

    private async Task<List<string>> LoadColumnsAsync(string table)
    {
        List<string> columns = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }
        return columns;
    }

    private async Task<List<string>> LoadIndexNamesAsync()
    {
        List<string> result = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT name
            FROM sqlite_master
            WHERE type = 'index' AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
            """;
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add(reader.GetString(0));
        }
        return result;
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
                ({IndividuallyDeletedRecipeId}, 'individually deleted recipe', '', '', 0, 0, 'tag', {LiveBookId}, {DeletedTime}),
                ({BookTrashedRecipeId}, 'book trashed recipe', '', '', 0, 0, 'tag', {DeletedBookId}, NULL),
                ({BookTrashedDeletedRecipeId}, 'book trashed deleted recipe', '', '', 0, 0, 'tag', {DeletedBookId}, {DeletedTime});
            """
        );

        await migrator.MigrateAsync(PreviousMigration);

        // Simulate entity rows whose tracker row was already dropped by the old exporter.
        await _dbContext.Database.ExecuteSqlRawAsync(
            $"""
            DELETE FROM "SearchExtractionTrackers"
            WHERE ("RowKind" = 1 AND "RecipeFk" IN ({LiveRecipeId}, {IndividuallyDeletedRecipeId}))
                OR ("RowKind" = 2 AND "RecipeBookFk" = {DeletedBookId});
            """
        );

        await migrator.MigrateAsync();
    }
}
