using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Mcp.Models;
using Reciplex.Server.SearchExporter;

namespace Reciplex.Server.Mcp.Discovery;

/// <summary>
/// Maps search domain results to MCP result shapes.
/// </summary>
/// <param name="stringIdProvider">maps recipe and book ids to opaque keys</param>
public sealed class McpSearchMapper(IStringIdProvider stringIdProvider)
{
    /// <summary>
    /// Maps ordered search hits to unified result items.
    /// </summary>
    /// <param name="result">the search domain result</param>
    /// <param name="maxItems">the maximum number of hits to map</param>
    /// <returns>the mapped items in relevance order</returns>
    public IReadOnlyList<SearchResultItem> Map(SearchResultDao result, int maxItems)
    {
        Dictionary<long, RecipeListEntryDao> recipes = [];
        foreach (RecipeListEntryDao recipe in result.Recipes)
        {
            recipes[recipe.Id] = recipe;
        }

        Dictionary<long, RecipeBookConciseDao> books = [];
        foreach (RecipeBookConciseDao book in result.RecipeBooks)
        {
            books[book.Id] = book;
        }

        List<SearchResultItem> items = [];
        foreach (SearchIdPointer hit in result.Hits.Take(maxItems))
        {
            switch (hit.Kind)
            {
                case RecipeBookSearchIndexDocumentKind.Recipe:
                    if (!recipes.TryGetValue(hit.Id, out RecipeListEntryDao? recipe))
                    {
                        throw new InvalidOperationException(
                            "Search result recipe lookup is missing."
                        );
                    }

                    items.Add(
                        new RecipeSearchResultItem
                        {
                            RecipeKey = stringIdProvider.AsString(recipe.Id),
                            BookKey = stringIdProvider.AsString(recipe.BookId),
                            Name = recipe.Name,
                            ShortDescription = recipe.ShortDescription,
                        }
                    );
                    break;
                case RecipeBookSearchIndexDocumentKind.RecipeBook:
                    if (!books.TryGetValue(hit.Id, out RecipeBookConciseDao? book))
                    {
                        throw new InvalidOperationException(
                            "Search result book lookup is missing."
                        );
                    }

                    items.Add(
                        new BookSearchResultItem
                        {
                            BookKey = stringIdProvider.AsString(book.Id),
                            Name = book.Name,
                            ShortDescription = book.ShortDescription,
                        }
                    );
                    break;
                default:
                    throw new InvalidOperationException("Unexpected search result kind.");
            }
        }

        return items;
    }
}
