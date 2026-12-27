using Microsoft.EntityFrameworkCore;

namespace Reciplex.Server.Mcp.Search;

/// <summary>
/// EF Core context for the in-memory MCP tool search base table.
/// </summary>
/// <param name="options">the context options</param>
public sealed class McpToolSearchDbContext(DbContextOptions<McpToolSearchDbContext> options)
    : DbContext(options)
{
    /// <summary>
    /// Indexed workflow tools.
    /// </summary>
    public DbSet<McpToolSearchDbObject> Tools => Set<McpToolSearchDbObject>();

    /// <summary>
    /// Configures the base table columns and indexes.
    /// </summary>
    /// <param name="modelBuilder">the model builder</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<McpToolSearchDbObject>(entity =>
        {
            entity.ToTable("mcp_tools");
            entity.HasKey(tool => tool.Id);
            entity.Property(tool => tool.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(tool => tool.Name).HasColumnName("name").IsRequired();
            entity.Property(tool => tool.Category).HasColumnName("category").IsRequired();
            entity.Property(tool => tool.Summary).HasColumnName("summary").IsRequired();
            entity.HasIndex(tool => tool.Name).IsUnique();
        });
    }
}
