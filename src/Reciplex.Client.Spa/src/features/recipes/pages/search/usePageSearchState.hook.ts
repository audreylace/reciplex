import { useState, useEffect } from "react";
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
  const [state, setState] = useState<ISearchPageState>({
    searchString: searchQueryString,
    filterKind: filterAndSearch.filterKind,
    searchResultKind: filterAndSearch.searchResultKind,
    bookFilter: booksQueryString,
    dialogOpen: dialogQueryString === "true",
  });

  useEffect(() => {
    const handle = setTimeout(() => {
      setSearchParams({
        q: state.searchString,
        filter: state.filterKind,
        books: state.bookFilter,
        dialog: state.dialogOpen ? "true" : "false",
      });
    }, 100);

    return () => clearTimeout(handle);
  }, [
    state.filterKind,
    state.searchString,
    setSearchParams,
    state.bookFilter,
    state.dialogOpen,
  ]);

  const updateBookFilter = (bookIds: string[]) => {
    setState((prevState) => {
      if (prevState.bookFilter.length === 0 && bookIds.length === 0) {
        return prevState;
      }

      if (prevState.bookFilter.length !== bookIds.length) {
        return { ...prevState, bookFilter: bookIds };
      }

      const currentSet = new Set();
      prevState.bookFilter.forEach((id) => currentSet.add(id));

      if (bookIds.some((id) => !currentSet.has(id))) {
        return { ...prevState, bookFilter: bookIds };
      }

      return prevState;
    });
  };

  const updateSearchString = (newValue: string) => {
    setState((prevState) => {
      if (newValue === prevState.searchString) {
        return prevState;
      }
      return { ...prevState, searchString: newValue };
    });
  };

  const updateFilterKind = (newValue: string) => {
    setState((prevState) => {
      const newMappedValue = mapDocumentKind(newValue);

      if (newMappedValue.filterKind === prevState.filterKind) {
        return prevState;
      }

      return {
        ...prevState,
        filterKind: newMappedValue.filterKind,
        searchResultKind: newMappedValue.searchResultKind,
      };
    });
  };

  const updateOpen = (newValue: boolean) => {
    setState((prevState) => {
      if (prevState.dialogOpen === newValue) {
        return prevState;
      }

      return { ...prevState, dialogOpen: newValue };
    });
  };

  return {
    state: state,
    updateBookFilter,
    updateSearchString,
    updateFilterKind,
    updateOpen: updateOpen,
    hasFiltersApplied:
      state.bookFilter.length > 0 || state.filterKind !== "none",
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
