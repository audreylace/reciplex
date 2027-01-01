using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;

namespace Reciplex.Server.Database.DbObjects;

/// <summary>
/// A recipe held inside of a <see cref="RecipeBookDbObject"/>
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Index on ( <see cref="RecipeBookFk"/>, <see cref="IsTrashed"/> )</item>
/// <item>Partial index on ( <see cref="UserTrashedTime"/>, <see cref="Id"/> ) for trashed recipes</item>
/// <item>Partial index on <see cref="UserPurgeAfter"/> for trashed recipes</item>
/// <item>Check constraint ensuring <see cref="IsTrashed"/> matches the trash timestamps</item>
/// </list>
/// </remarks>
public class RecipeDbObject
{
    /// <summary>
    /// Max length for <see cref="Name"/>
    /// </summary>
    public const int NameMaxLength = 128;

    /// <summary>
    /// Max length for <see cref="ShortDescription"/>
    /// </summary>
    public const int ShortDescriptionMaxLength = 256;

    /// <summary>
    /// Max length for <see cref="Details"/>
    /// </summary>
    public const int DetailsMaxLength = 1024 * 1024; // 1MB

    /// <summary>
    /// Primary key
    /// </summary>
    [Key]
    public long Id { get; set; }

    /// <summary>
    /// Name of the recipe
    /// </summary>
    [MaxLength(NameMaxLength)]
    public string Name { get; set; } = "";

    /// <summary>
    /// Recipe short description
    /// </summary>
    [MaxLength(ShortDescriptionMaxLength)]
    public string ShortDescription { get; set; } = "";

    /// <summary>
    /// Recipe markdown details
    /// </summary>
    [MaxLength(DetailsMaxLength)]
    public string Details { get; set; } = "";

    /// <summary>
    /// When the recipe was modified
    /// </summary>
    public required long LastModified { get; set; }

    /// <summary>
    /// When the recipe was created
    /// </summary>
    public required long Created { get; init; }

    /// <summary>
    /// The concurrency tag
    /// </summary>
    [ConcurrencyCheck]
    public required string ConcurrencyTag { get; set; } = "";

    /// <summary>
    /// The book holding this recipe
    /// </summary>
    [DisallowNull]
    [ForeignKey(nameof(RecipeBookFk))]
    [Required]
    [DeleteBehavior(DeleteBehavior.Restrict)]
    public RecipeBookDbObject? RecipeBook { get; set; }

    /// <summary>
    /// Database FK to <see cref="RecipeBookDbObject"/> for property <see cref="RecipeBook"/>
    /// </summary>
    public long RecipeBookFk { get; init; }

    /// <summary>
    /// Timestamp when the recipe was explicitly trashed by a user
    /// </summary>
    public long? UserTrashedTime { get; set; }

    /// <summary>
    /// Timestamp after which the recipe may be permanently purged
    /// </summary>
    public long? UserPurgeAfter { get; set; }

    /// <summary>
    /// Timestamp when the owning book was trashed
    /// </summary>
    public long? BookTrashedTime { get; set; }

    /// <summary>
    /// Materialized effective trash state. True when <see cref="UserTrashedTime"/>
    /// or <see cref="BookTrashedTime"/> is set.
    /// </summary>
    public bool IsTrashed { get; set; }
}
