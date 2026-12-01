import { useInfiniteQuery } from "@tanstack/react-query";
import { useActiveUserKey } from "../../auth/hooks/useActiveUser.hook";
import { useRecipeStoreContext } from "./useRecipeStoreContext.hook";
import { searchRecipesQueryKey } from "../utils/recipe-queries/recipe-query-key-factory";
import type { ISearchResult, SearchResultKind } from "../services/recipe-types";

/**
 * hook to search for recipes in a book. See `IUseSearchRecipeInBookArgs` for hook arguments.
 * @param args hook arguments
 * @returns query result
 */
export function useSearchRecipesAndBooks(args?: IUseSearchRecipesAndBooksArgs) {
  const searchString = (args?.searchString ?? "").trim();
  const disable = !!args?.disable;
  const limit = args?.limit ?? 10; // default to 10 results

  if (limit < 1) {
    throw new Error("limit, when set, must be 1 or more");
  }

  const userKey = useActiveUserKey();
  const recipeStore = useRecipeStoreContext();

  const isEnabled = !!(!disable && userKey && limit > 0);
  return useInfiniteQuery({
    queryKey: searchRecipesQueryKey(userKey ?? "", args?.books ?? [], {
      searchString,
      kind: args?.kind ?? [],
      limit: limit,
    }),
    initialPageParam: 0,
    getNextPageParam: (lastPage: ISearchResult) => lastPage.nextPageOffset,
    getPreviousPageParam: (lastPage: ISearchResult) =>
      lastPage.previousPageOffset,
    enabled: isEnabled,
    queryFn: async ({ pageParam }) => {
      if (!isEnabled) {
        throw Error("query is not enabled");
      }
      return recipeStore.search(userKey, searchString, {
        books: args?.books,
        offset: pageParam,
        limit: limit,
        kind: args?.kind ?? [],
      });
    },
  });
}

/**
 * args for the `useSearchRecipesInBook` hook which is used to search recipe records in a book
 */
export interface IUseSearchRecipesAndBooksArgs {
  /**
   * set to true to disable the query. By default the query is enabled
   */
  disable?: boolean;
  /**
   * the user's search string, if not set or empty then the search is disabled
   */
  searchString?: string;
  /**
   * number of entries to return in a single search page. Defaults to 10.
   */
  limit?: number;
  /**
   * the id of the books to limit the search to
   */
  books?: string[];
  /**
   * limit to search kind
   */
  kind?: SearchResultKind[];
}
