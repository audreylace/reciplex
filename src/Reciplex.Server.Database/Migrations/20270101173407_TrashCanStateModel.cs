using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reciplex.Server.Database.Migrations;

/// <inheritdoc />
public partial class TrashCanStateModel : Migration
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
        migrationBuilder.DropIndex(name: "IX_Recipes_IsDeleted", table: "Recipes");

        migrationBuilder.DropIndex(name: "IX_Recipes_RecipeBookFk", table: "Recipes");

        migrationBuilder.DropIndex(
            name: "IX_RecipeBooks_IsDeleted_NextDeletePoll",
            table: "RecipeBooks"
        );

        migrationBuilder.RenameColumn(name: "IsDeleted", table: "Recipes", newName: "IsTrashed");

        migrationBuilder.RenameColumn(
            name: "DeletedTime",
            table: "Recipes",
            newName: "UserTrashedTime"
        );

        migrationBuilder.RenameColumn(
            name: "DeletedTime",
            table: "RecipeBooks",
            newName: "TrashedTime"
        );

        migrationBuilder.AddColumn<long>(
            name: "BookTrashedTime",
            table: "Recipes",
            type: "INTEGER",
            nullable: true
        );

        migrationBuilder.AddColumn<long>(
            name: "UserPurgeAfter",
            table: "Recipes",
            type: "INTEGER",
            nullable: true
        );

        migrationBuilder.AddColumn<long>(
            name: "PurgeAfter",
            table: "RecipeBooks",
            type: "INTEGER",
            nullable: true
        );

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // Preserve existing deletions as already-due trash so they do not gain a new
        // retention grace period. Existing deleted recipes in deleted books are attributed
        // to the book; other deleted recipes are attributed to the user.
        migrationBuilder.Sql(
            $"""
            UPDATE "RecipeBooks"
            SET "PurgeAfter" = {now},
                "NextDeletePoll" = 0,
                "NextDeletePollCounter" = 0
            WHERE "TrashedTime" IS NOT NULL;

            UPDATE "Recipes"
            SET "BookTrashedTime" = (
                    SELECT book."TrashedTime"
                    FROM "RecipeBooks" AS book
                    WHERE book."Id" = "Recipes"."RecipeBookFk"
                ),
                "UserTrashedTime" = NULL,
                "UserPurgeAfter" = NULL,
                "IsTrashed" = 1
            WHERE EXISTS (
                SELECT 1
                FROM "RecipeBooks" AS book
                WHERE book."Id" = "Recipes"."RecipeBookFk"
                    AND book."TrashedTime" IS NOT NULL
            );

            UPDATE "Recipes"
            SET "UserTrashedTime" = COALESCE("UserTrashedTime", {now}),
                "UserPurgeAfter" = {now},
                "BookTrashedTime" = NULL,
                "IsTrashed" = 1
            WHERE "IsTrashed" = 1
                AND NOT EXISTS (
                    SELECT 1
                    FROM "RecipeBooks" AS book
                    WHERE book."Id" = "Recipes"."RecipeBookFk"
                        AND book."TrashedTime" IS NOT NULL
                );

            UPDATE "Recipes"
            SET "BookTrashedTime" = NULL,
                "UserTrashedTime" = NULL,
                "UserPurgeAfter" = NULL,
                "IsTrashed" = 0
            WHERE "IsTrashed" = 0
                AND NOT EXISTS (
                    SELECT 1
                    FROM "RecipeBooks" AS book
                    WHERE book."Id" = "Recipes"."RecipeBookFk"
                        AND book."TrashedTime" IS NOT NULL
                );

            UPDATE "Recipes"
            SET "IsTrashed" = CASE
                WHEN "UserTrashedTime" IS NOT NULL OR "BookTrashedTime" IS NOT NULL THEN 1
                ELSE 0
            END;
            """
        );

        // Trackers for entities that still exist are only created at entity creation time.
        // Existing rows for trashed entities must remove any document that may still be
        // in the index. Missing rows are backfilled so trashed entities can be restored and
        // purged: trashed entities are already absent from the index, active entities need
        // extraction.
        migrationBuilder.Sql(
            """
            UPDATE "SearchExtractionTrackers"
            SET "ExtractionStatus" = 3,
                "RetryCount" = 0,
                "NextRetryTime" = NULL
            WHERE "ExtractionStatus" IN (1, 2)
                AND (
                    EXISTS (
                        SELECT 1
                        FROM "Recipes" AS recipe
                        WHERE recipe."Id" = "SearchExtractionTrackers"."RecipeFk"
                            AND recipe."IsTrashed" = 1
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM "RecipeBooks" AS book
                        WHERE book."Id" = "SearchExtractionTrackers"."RecipeBookFk"
                            AND book."TrashedTime" IS NOT NULL
                    )
                );

            INSERT INTO "SearchExtractionTrackers"
                ("RecipeFk", "RecipeBookFk", "RetryCount", "ExtractionStatus", "RowKind")
            SELECT "Id", "RecipeBookFk", 0, CASE WHEN "IsTrashed" = 1 THEN 4 ELSE 1 END, 1
            FROM "Recipes" AS recipe
            WHERE NOT EXISTS (
                SELECT 1
                FROM "SearchExtractionTrackers" AS tracker
                WHERE tracker."RowKind" = 1 AND tracker."RecipeFk" = recipe."Id"
            );

            INSERT INTO "SearchExtractionTrackers"
                ("RecipeFk", "RecipeBookFk", "RetryCount", "ExtractionStatus", "RowKind")
            SELECT NULL, "Id", 0, CASE WHEN "TrashedTime" IS NOT NULL THEN 4 ELSE 1 END, 2
            FROM "RecipeBooks" AS book
            WHERE NOT EXISTS (
                SELECT 1
                FROM "SearchExtractionTrackers" AS tracker
                WHERE tracker."RowKind" = 2 AND tracker."RecipeBookFk" = book."Id"
            );
            """
        );

        migrationBuilder.DropColumn(name: "IsDeleted", table: "RecipeBooks");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Recipes_IsTrashed",
            table: "Recipes",
            sql: "\"IsTrashed\" = (\"UserTrashedTime\" IS NOT NULL OR \"BookTrashedTime\" IS NOT NULL)"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_RecipeBookFk_IsTrashed",
            table: "Recipes",
            columns: new[] { "RecipeBookFk", "IsTrashed" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_UserPurgeAfter",
            table: "Recipes",
            column: "UserPurgeAfter",
            filter: "\"IsTrashed\" = 1 AND \"UserPurgeAfter\" IS NOT NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_UserTrashedTime_Id",
            table: "Recipes",
            columns: new[] { "UserTrashedTime", "Id" },
            filter: "\"IsTrashed\" = 1 AND \"UserTrashedTime\" IS NOT NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBooks_OwnerFk_Trashed",
            table: "RecipeBooks",
            column: "OwnerFk",
            filter: "\"TrashedTime\" IS NOT NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBooks_PurgeAfter",
            table: "RecipeBooks",
            column: "PurgeAfter",
            filter: "\"TrashedTime\" IS NOT NULL"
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
        migrationBuilder.DropIndex(name: "IX_Recipes_RecipeBookFk_IsTrashed", table: "Recipes");

        migrationBuilder.DropIndex(name: "IX_Recipes_UserPurgeAfter", table: "Recipes");

        migrationBuilder.DropIndex(name: "IX_Recipes_UserTrashedTime_Id", table: "Recipes");

        migrationBuilder.DropCheckConstraint(name: "CK_Recipes_IsTrashed", table: "Recipes");

        migrationBuilder.DropIndex(name: "IX_RecipeBooks_OwnerFk_Trashed", table: "RecipeBooks");

        migrationBuilder.DropIndex(name: "IX_RecipeBooks_PurgeAfter", table: "RecipeBooks");

        migrationBuilder.Sql(
            """
            UPDATE "SearchExtractionTrackers"
            SET "ExtractionStatus" = 3
            WHERE "ExtractionStatus" = 4;

            UPDATE "Recipes"
            SET "UserTrashedTime" = COALESCE("UserTrashedTime", "BookTrashedTime");
            """
        );

        migrationBuilder.DropColumn(name: "BookTrashedTime", table: "Recipes");

        migrationBuilder.DropColumn(name: "UserPurgeAfter", table: "Recipes");

        migrationBuilder.DropColumn(name: "PurgeAfter", table: "RecipeBooks");

        migrationBuilder.RenameColumn(
            name: "UserTrashedTime",
            table: "Recipes",
            newName: "DeletedTime"
        );

        migrationBuilder.RenameColumn(name: "IsTrashed", table: "Recipes", newName: "IsDeleted");

        migrationBuilder.RenameColumn(
            name: "TrashedTime",
            table: "RecipeBooks",
            newName: "DeletedTime"
        );

        migrationBuilder.AddColumn<bool>(
            name: "IsDeleted",
            table: "RecipeBooks",
            type: "INTEGER",
            nullable: false,
            defaultValue: false
        );

        migrationBuilder.Sql(
            """
            UPDATE "RecipeBooks"
            SET "IsDeleted" = CASE WHEN "DeletedTime" IS NULL THEN 0 ELSE 1 END;

            UPDATE "Recipes"
            SET "IsDeleted" = CASE WHEN "DeletedTime" IS NULL THEN 0 ELSE 1 END;
            """
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_IsDeleted",
            table: "Recipes",
            column: "IsDeleted"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_RecipeBookFk",
            table: "Recipes",
            column: "RecipeBookFk"
        );

        migrationBuilder.CreateIndex(
            name: "IX_RecipeBooks_IsDeleted_NextDeletePoll",
            table: "RecipeBooks",
            columns: new[] { "IsDeleted", "NextDeletePoll" }
        );
    }
}
