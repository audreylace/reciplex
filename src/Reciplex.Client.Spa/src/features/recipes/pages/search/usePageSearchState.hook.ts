import { useSearchParams } from "react-router";
import type { SearchResultKind } from "../../services/recipe-types";

/**
 * Hook that manages the input search state
 * @returns state object that is used to render the component
 */
export function usePageSearchState(): IUsePageSearchStateReturn {
  const [searchParams, setSearchParams] = useSearchParams();

  const searchQueryString = searchParams.get("q") ?? "";
  const filterQueryString = searchParams.get("filter");
  const booksQueryString = searchParams.getAll("books") ?? [];
  const dialogQueryString = searchParams.get("dialog") ?? "";

  const filterAndSearch = mapDocumentKind(filterQueryString ?? "");

  const updateBookFilter = (newBooks: string[]) => {
    setSearchParams((queryParams) => {
      const prevBooks = queryParams.getAll("books");
      if (prevBooks.length === 0 && newBooks.length === 0) {
        return queryParams;
      }

      if (prevBooks.length !== newBooks.length) {
        queryParams.delete("books");
        newBooks.forEach((b) => queryParams.append("books", b));
        return queryParams;
      }

      const currentSet = new Set();
      prevBooks.forEach((id) => currentSet.add(id));

      if (newBooks.some((id) => !currentSet.has(id))) {
        queryParams.delete("books");
        newBooks.forEach((b) => queryParams.append("books", b));
        return queryParams;
      }

      return queryParams;
    });
  };

  const updateSearchString = (newValue: string) => {
    setSearchParams((prev) => {
      if (prev.get("q") ?? "" !== newValue) {
        if (newValue.length < 1) {
          prev.delete("q");
        } else {
          prev.set("q", newValue);
        }
      }

      return prev;
    });
  };

  const updateFilterKind = (newValue: string) => {
    setSearchParams((prev) => {
      const newMappedValue = mapDocumentKind(newValue);

      if (prev.get("filter") ?? "none" !== newMappedValue.filterKind) {
        if (newMappedValue.filterKind === "none") {
          prev.delete("filter");
        } else {
          prev.set("filter", newMappedValue.filterKind);
        }
      }

      return prev;
    });
  };

  const updateOpen = (newValue: boolean) => {
    setSearchParams((prev) => {
      if (newValue) {
        prev.set("dialog", "true");
      } else {
        prev.delete("dialog");
      }

      return prev;
    });
  };

  return {
    state: {
      searchString: searchQueryString,
      filterKind: filterAndSearch.filterKind,
      searchResultKind: filterAndSearch.searchResultKind,
      bookFilter: booksQueryString,
      dialogOpen: dialogQueryString === "true",
    },
    updateBookFilter,
    updateSearchString,
    updateFilterKind,
    updateOpen: updateOpen,
    hasFiltersApplied:
      booksQueryString.length > 0 || filterAndSearch.filterKind !== "none",
  };
}

/**
 * Return from `usePageSearchState(...)`
 */
interface IUsePageSearchStateReturn {
  /**
   * the current page state
   */
  state: ISearchPageState;
  /**
   * true when there are filters applied
   */
  hasFiltersApplied: boolean;
  /**
   * Action updating the search string
   * @param newValue the new search value
   */
  updateSearchString: (newValue: string) => void;
  /**
   * Action updating the filter kind
   * @param filterKind the new filter kind
   */
  updateFilterKind: (filterKind: string) => void;
  /**
   * Sets the set of books to search
   * @param bookIds the new set of book ids. Empty disables the filter.
   */
  updateBookFilter: (bookIds: string[]) => void;
  /**
   * Sets the open flag
   * @param open new open flag
   */
  updateOpen: (open: boolean) => void;
}

/**
 * Computes state from `filterKindString`. Here the string comes from the radio options of the dialog.
 * @param filterKindString maps a filter kind string into a tuple.
 * @returns first value is the mapped `FilterKindType` and second is the `SearchResultKind[]`.
 * Both values are derived from `filterKindString`.
 */
function mapDocumentKind(filterKindString: string) {
  let filterKind: FilterKindType = "none";
  let searchResultKind: SearchResultKind[] = ["recipe", "book"];
  switch (filterKindString) {
    case "recipe":
      filterKind = "recipe";
      searchResultKind = ["recipe"];
      break;
    case "book":
      filterKind = "book";
      searchResultKind = ["book"];
      break;
  }

  return { filterKind, searchResultKind };
}

/**
 * State for the search page
 */
interface ISearchPageState {
  /**
   * The current filter string
   */
  searchString: string;
  /**
   * Document filter kind for the dialog UI
   */
  filterKind: FilterKindType;
  /**
   * Filter values for the data hook. Derived from `filterKind`.
   */
  searchResultKind: SearchResultKind[];
  /**
   * Restricted set of books to run the search in
   */
  bookFilter: string[];
  /**
   * If the dialog is open
   */
  dialogOpen: boolean;
}

/**
 * dialog filter kind
 */
type FilterKindType = "book" | "recipe" | "none";
