import { useEffect, useMemo, useState } from "react";
import { useSearchRecipesAndBooks } from "./useSearchRecipesAndBooks.hook";
import type {
  IConciseRecipeBookModel,
  IRecipeListEntryJsonResponse,
  SearchResultKind,
} from "../services/recipe-types";

/**
 * hook for building a search control on recipe, books, or both.
 * @param args hook args
 * @returns a object of type `IUseRecipeAndBookSearchReturn`
 */
export function useRecipeAndBookSearch({
  searchString,
  searchResultKind,
  bookFilter,
  limit,
  disable,
}: IUseRecipeAndBookSearchArgs): IUseRecipeAndBookSearchReturn {
  const [searchStringValue, setSearchStringValue] = useState(searchString);

  const query = useSearchRecipesAndBooks({
    searchString: searchStringValue,
    kind: searchResultKind,
    books: bookFilter,
    limit: limit,
    disable: disable,
  });

  // rate limit search requests
  useEffect(() => {
    const handle = setTimeout(() => {
      setSearchStringValue(searchString);
    }, 300);

    return () => {
      clearTimeout(handle);
    };
  }, [searchString]);

  const listToRender = useMemo(() => {
    const hitsData: TaggedSearchDataUnionType[] = [];
    const books: Record<string, IConciseRecipeBookModel> = {};
    const recipes: Record<string, IRecipeListEntryJsonResponse> = {};

    for (const page of query.data?.pages ?? []) {
      const hits = page.hits ?? [];
      (page.books ?? []).forEach((b) => (books[b.id] = books[b.id] || b));
      (page.recipes ?? []).forEach(
        (r) => (recipes[r.recipeKey] = recipes[r.recipeKey] || r),
      );

      for (const ptr of hits) {
        if (
          ptr.kind === "recipe" &&
          recipes[ptr.documentKey] &&
          books[recipes[ptr.documentKey].bookKey]
        ) {
          hitsData.push({
            kind: "recipe",
            recipe: recipes[ptr.documentKey],
            book: books[recipes[ptr.documentKey].bookKey],
            renderKey: `r_${recipes[ptr.documentKey].recipeKey}`,
          });
        } else if (ptr.kind === "book" && books[ptr.documentKey]) {
          hitsData.push({
            kind: "book",
            book: books[ptr.documentKey],
            renderKey: `b_${books[ptr.documentKey].id}`,
          });
        }
      }
    }

    return hitsData;
  }, [query.data?.pages]);

  return {
    data: listToRender,
    isLoading: !!(query.isPending && query.isEnabled),
    isError: query.isEnabled && query.isError,
    fetchNextPage: query.hasNextPage ? query.fetchNextPage : undefined,
    fetchingNextPage: query.isFetchingNextPage,
    fetchingNextPageError: query.isFetchNextPageError,
  };
}

/**
 * Shape of the individual objects in the list of results rendered to screen
 */
export type TaggedSearchDataUnionType =
  | {
      kind: "recipe";
      recipe: IRecipeListEntryJsonResponse;
      book: IConciseRecipeBookModel;
      renderKey: string;
    }
  | { kind: "book"; book: IConciseRecipeBookModel; renderKey: string };

/**
 * shape of the object passed to the `useSearchPageData` hook
 */
interface IUseRecipeAndBookSearchArgs {
  /**
   * the current search string
   */
  searchString: string;
  /**
   * the set of documents to retrieve
   */
  searchResultKind?: SearchResultKind[];
  /**
   * only books and recipes inside these books are considered in the search
   */
  bookFilter?: string[];
  /**
   * the number of results
   */
  limit?: number;
  /**
   * Set to true to disable data fetch
   */
  disable?: boolean;
}

/**
 * shape of the object returned from the `useSearchPageData` hook
 */
interface IUseRecipeAndBookSearchReturn {
  /**
   * The data to render
   */
  data: TaggedSearchDataUnionType[];
  /**
   * True when the first load has not yet completed
   */
  isLoading: boolean;
  /**
   * True when the first load failed
   */
  isError: boolean;
  /**
   * Method for requesting the next page. Only populated when there is a next page to fetch.
   */
  fetchNextPage?: () => void;
  /**
   * true then the next page is being fetched
   */
  fetchingNextPage: boolean;
  /**
   * true when fetching the next page failed
   */
  fetchingNextPageError: boolean;
}
