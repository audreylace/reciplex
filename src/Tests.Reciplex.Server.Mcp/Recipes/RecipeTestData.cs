using NodaTime;
using Reciplex.Server.Database.RecipesDomain;

namespace Tests.Reciplex.Server.Mcp.Recipes;

internal static class RecipeTestData
{
    public const string CreatedText = "2023-11-14T22:13:20Z";
    public const string LastModifiedText = "2023-11-14T22:15:00Z";
    public static readonly Instant Created = Instant.FromUnixTimeSeconds(1_700_000_000);
    public static readonly Instant LastModified = Instant.FromUnixTimeSeconds(1_700_000_100);

    public static RecipeDao CreateRecipe(
        long id = 20,
        long bookId = 10,
        string name = "Tomato Soup",
        string shortDescription = "Warm and comforting",
        string details = "# Tomato Soup\n\nSimmer tomatoes.",
        string concurrencyTag = "v1",
        bool mayEdit = true,
        Instant? created = null,
        Instant? lastModified = null
    ) =>
        new()
        {
            Id = id,
            BookId = bookId,
            Name = name,
            ShortDescription = shortDescription,
            Details = details,
            ConcurrencyTag = concurrencyTag,
            MayEdit = mayEdit,
            Created = created ?? Created,
            LastModified = lastModified ?? LastModified,
        };

    public static RecipeListEntryDao CreateEntry(
        long id = 20,
        long bookId = 10,
        string name = "Tomato Soup",
        string shortDescription = "Warm and comforting",
        string concurrencyTag = "v1"
    ) =>
        new()
        {
            Id = id,
            BookId = bookId,
            Name = name,
            ShortDescription = shortDescription,
            ConcurrencyTag = concurrencyTag,
        };
}
