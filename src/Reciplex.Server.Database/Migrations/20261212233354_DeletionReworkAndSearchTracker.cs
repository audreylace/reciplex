using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reciplex.Server.Database.Migrations;

/// <inheritdoc />
public partial class DeletionReworkAndSearchTracker : Migration
{
    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Style",
        "IDE0300:Simplify collection initialization",
        Justification = "Generated code"
    )]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1861:Avoid constant arrays as arguments",
        Justification = "Generated code"
    )]
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Recipes_Deleted", table: "Recipes");

        migrationBuilder.DropIndex(name: "IX_RecipeBooks_Deleted", table: "RecipeBooks");

        migrationBuilder.DropIndex(
            name: "IX_RecipeBookAccessEntries_UserFk",
            table: "RecipeBookAccessEntries"
        );

        migrationBuilder.RenameColumn(name: "Deleted", table: "Users", newName: "DeletedTime");

        migrationBuilder.RenameColumn(name: "Deleted", table: "Recipes", newName: "DeletedTime");

        migrationBuilder.RenameColumn(
            name: "Deleted",
            table: "RecipeBooks",
            newName: "DeletedTime"
        );

        migrationBuilder.AddColumn<bool>(
            name: "IsDeleted",
            table: "Users",
            type: "INTEGER",
            nullable: false,
            defaultValue: false
        );

        migrationBuilder.AddColumn<long>(
            name: "NextDeletePoll",
            table: "Users",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L
        );

        migrationBuilder.AddColumn<long>(
            name: "NextDeletePollCounter",
            table: "Users",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L
        );

        migrationBuilder.AddColumn<bool>(
            name: "IsDeleted",
            table: "Recipes",
            type: "INTEGER",
            nullable: false,
            defaultValue: false
        );

        migrationBuilder.AddColumn<bool>(
            name: "IsDeleted",
            table: "RecipeBooks",
            type: "INTEGER",
            nullable: false,
            defaultValue: false
        );

        migrationBuilder.AddColumn<long>(
            name: "NextDeletePoll",
            table: "RecipeBooks",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L
        );

        migrationBuilder.AddColumn<long>(
            name: "NextDeletePollCounter",
            table: "RecipeBooks",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L
        );

        // The old nullable Deleted timestamp becomes DeletedTime, so IsDeleted is derived
        // from it. Rows flagged deleted also start due for cleanup because NextDeletePoll
        // defaults to 0.
        migrationBuilder.Sql(
            """
            UPDATE "Users" SET "IsDeleted" = CASE WHEN "DeletedTime" IS NULL THEN 0 ELSE 1 END;
            UPDATE "Recipes" SET "IsDeleted" = CASE WHEN "DeletedTime" IS NULL THEN 0 ELSE 1 END;
            UPDATE "RecipeBooks" SET "IsDeleted" = CASE WHEN "DeletedTime" IS NULL THEN 0 ELSE 1 END;
            """
        );

        migrationBuilder.CreateTable(
            name: "SearchExtractionTrackers",
            columns: table => new
            {
                Id = table
                    .Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                RecipeFk = table.Column<long>(type: "INTEGER", nullable: true),
                RecipeBookFk = table.Column<long>(type: "INTEGER", nullable: false),
                LeaseExpireTime = table.Column<long>(type: "INTEGER", nullable: true),
                LeaseToken = table.Column<string>(type: "TEXT", nullable: true),
                RetryCount = table.Column<int>(type: "INTEGER", nullable: false),
                NextRetryTime = table.Column<long>(type: "INTEGER", nullable: true),
                ExtractionStatus = table.Column<int>(type: "INTEGER", nullable: false),
                RowKind = table.Column<int>(type: "INTEGER", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SearchExtractionTrackers", x => x.Id);
                table.ForeignKey(
                    name: "FK_SearchExtractionTrackers_RecipeBooks_RecipeBookFk",
                    column: x => x.RecipeBookFk,
                    principalTable: "RecipeBooks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_SearchExtractionTrackers_Recipes_RecipeFk",
                    column: x => x.RecipeFk,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Users_IsDeleted",
            table: "Users",
            column: "IsDeleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Users_IsDeleted_NextDeletePoll",
            table: "Users",
            columns: new[] { "IsDeleted", "NextDeletePoll" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_IsDeleted",
            table: "Recipes",
            column: "IsDeleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBooks_IsDeleted_NextDeletePoll",
            table: "RecipeBooks",
            columns: new[] { "IsDeleted", "NextDeletePoll" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_ExtractionStatus_LeaseExpireTime_NextRetryTime_RetryCount",
            table: "SearchExtractionTrackers",
            columns: new[] { "ExtractionStatus", "LeaseExpireTime", "NextRetryTime", "RetryCount" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_ExtractionStatus_RetryCount",
            table: "SearchExtractionTrackers",
            columns: new[] { "ExtractionStatus", "RetryCount" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_LeaseExpireTime",
            table: "SearchExtractionTrackers",
            column: "LeaseExpireTime"
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_LeaseToken_LeaseExpireTime",
            table: "SearchExtractionTrackers",
            columns: new[] { "LeaseToken", "LeaseExpireTime" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_RecipeBookFk",
            table: "SearchExtractionTrackers",
            column: "RecipeBookFk"
        );

        migrationBuilder.CreateIndex(
            name: "IX_SearchExtractionTrackers_RecipeFk",
            table: "SearchExtractionTrackers",
            column: "RecipeFk"
        );

        // Rows only get tracker entries when they are created, so seed one for every existing
        // recipe and book. Soft-deleted rows are queued for deletion so their documents are
        // removed from the index instead of re-added.
        migrationBuilder.Sql(
            """
            INSERT INTO "SearchExtractionTrackers"
                ("RecipeFk", "RecipeBookFk", "RetryCount", "ExtractionStatus", "RowKind")
            SELECT "Id", "RecipeBookFk", 0, CASE WHEN "IsDeleted" = 1 THEN 3 ELSE 1 END, 1
            FROM "Recipes";

            INSERT INTO "SearchExtractionTrackers"
                ("RecipeFk", "RecipeBookFk", "RetryCount", "ExtractionStatus", "RowKind")
            SELECT NULL, "Id", 0, CASE WHEN "IsDeleted" = 1 THEN 3 ELSE 1 END, 2
            FROM "RecipeBooks";
            """
        );
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Style",
        "IDE0300:Simplify collection initialization",
        Justification = "Generated code"
    )]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1861:Avoid constant arrays as arguments",
        Justification = "Generated code"
    )]
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "SearchExtractionTrackers");

        migrationBuilder.DropIndex(name: "IX_Users_IsDeleted", table: "Users");

        migrationBuilder.DropIndex(name: "IX_Users_IsDeleted_NextDeletePoll", table: "Users");

        migrationBuilder.DropIndex(name: "IX_Recipes_IsDeleted", table: "Recipes");

        migrationBuilder.DropIndex(
            name: "IX_RecipeBooks_IsDeleted_NextDeletePoll",
            table: "RecipeBooks"
        );

        migrationBuilder.DropColumn(name: "IsDeleted", table: "Users");

        migrationBuilder.DropColumn(name: "NextDeletePoll", table: "Users");

        migrationBuilder.DropColumn(name: "NextDeletePollCounter", table: "Users");

        migrationBuilder.DropColumn(name: "IsDeleted", table: "Recipes");

        migrationBuilder.DropColumn(name: "IsDeleted", table: "RecipeBooks");

        migrationBuilder.DropColumn(name: "NextDeletePoll", table: "RecipeBooks");

        migrationBuilder.DropColumn(name: "NextDeletePollCounter", table: "RecipeBooks");

        migrationBuilder.RenameColumn(name: "DeletedTime", table: "Users", newName: "Deleted");

        migrationBuilder.RenameColumn(name: "DeletedTime", table: "Recipes", newName: "Deleted");

        migrationBuilder.RenameColumn(
            name: "DeletedTime",
            table: "RecipeBooks",
            newName: "Deleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_Deleted",
            table: "Recipes",
            column: "Deleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBooks_Deleted",
            table: "RecipeBooks",
            column: "Deleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBookAccessEntries_UserFk",
            table: "RecipeBookAccessEntries",
            column: "UserFk"
        );
    }
}
