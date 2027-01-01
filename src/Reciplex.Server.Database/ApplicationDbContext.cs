using Microsoft.EntityFrameworkCore;
using Reciplex.Server.Database.DbObjects;

namespace Reciplex.Server.Database;

/// <summary>
/// EF Core database context for the Recipe Application
/// </summary>
public class ApplicationDbContext : DbContext
{
    /// <summary>
    /// User DB objects
    /// </summary>
    public DbSet<UserDbObject> Users { get; set; }

    /// <summary>
    /// Recipe book DB objects
    /// </summary>
    public DbSet<RecipeBookDbObject> RecipeBooks { get; set; }

    /// <summary>
    /// Recipe DB objects
    /// </summary>
    public DbSet<RecipeDbObject> Recipes { get; set; }

    /// <summary>
    /// Set of access entries for recipe books
    /// </summary>
    public DbSet<AdditionalBookUserAccessDbObject> RecipeBookAccessEntries { get; set; }

    /// <summary>
    /// Recipe search extraction entries
    /// </summary>
    public DbSet<SearchExtractionStatusDbObject> SearchExtractionTrackers { get; set; }

    /// <summary>
    /// Constructor for ASP.NET
    /// </summary>
    /// <param name="options">Application settings</param>
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options) { }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RecipeBookDbObject>(entity =>
        {
            entity.HasIndex(book => book.OwnerFk, "IX_RecipeBooks_OwnerFk");
            entity
                .HasIndex(book => book.OwnerFk, "IX_RecipeBooks_OwnerFk_Trashed")
                .HasFilter("\"TrashedTime\" IS NOT NULL");
            entity.HasIndex(book => book.PurgeAfter).HasFilter("\"TrashedTime\" IS NOT NULL");
        });

        modelBuilder.Entity<RecipeDbObject>(entity =>
        {
            entity.ToTable(table =>
                table.HasCheckConstraint(
                    "CK_Recipes_IsTrashed",
                    "\"IsTrashed\" = (\"UserTrashedTime\" IS NOT NULL OR \"BookTrashedTime\" IS NOT NULL)"
                )
            );
            entity.HasIndex(recipe => new { recipe.RecipeBookFk, recipe.IsTrashed });
            entity
                .HasIndex(recipe => new { recipe.UserTrashedTime, recipe.Id })
                .HasFilter("\"IsTrashed\" = 1 AND \"UserTrashedTime\" IS NOT NULL");
            entity
                .HasIndex(recipe => recipe.UserPurgeAfter)
                .HasFilter("\"IsTrashed\" = 1 AND \"UserPurgeAfter\" IS NOT NULL");
        });
    }
}
