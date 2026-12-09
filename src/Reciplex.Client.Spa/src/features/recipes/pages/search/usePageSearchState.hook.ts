import { useState } from "react";
import { useSearchParams } from "react-router";
import type { SearchResultKind } from "../../services/recipe-types";

/**
 * Hook that manages the search page state.
 * The URL holds the applied state (`q`, `filter`, `books`, `dialog`). Dialog edits
 * live in a local draft and are committed to the URL when the dialog is applied.
 * @returns state object that is used to render the component
 */
export function usePageSearchState(): IUsePageSearchStateReturn {
  const [searchParams, setSearchParams] = useSearchParams();

  const searchQueryString = searchParams.get("q") ?? "";
  const filterQueryString = searchParams.get("filter");
  const booksQueryString = searchParams.getAll("books") ?? [];
  const dialogOpen = searchParams.get("dialog") === "true";

  const filterAndSearch = mapDocumentKind(filterQueryString ?? "");

  const [dialogDraft, setDialogDraft] = useState<IDialogDraft>({
    filterKind: "none",
    bookFilter: [],
  });

  const [prevDialogOpen, setPrevDialogOpen] = useState(false);

  // seed the draft from the applied state when the dialog opens
  if (dialogOpen !== prevDialogOpen) {
    setPrevDialogOpen(dialogOpen);
    if (dialogOpen) {
      setDialogDraft({
        filterKind: mapDocumentKind(filterQueryString ?? "").filterKind,
        bookFilter: booksQueryString,
      });
    }
  }

  const updateBookFilter = (newBooks: string[]) => {
    setDialogDraft((prev) => ({ ...prev, bookFilter: newBooks }));
  };

  const updateSearchString = (newValue: string) => {
    setSearchParams(
      (prev) => {
        if ((prev.get("q") ?? "") !== newValue) {
          if (newValue.length < 1) {
            prev.delete("q");
          } else {
            prev.set("q", newValue);
          }
        }

        return prev;
      },
      { replace: true },
    );
  };

  const updateFilterKind = (newValue: string) => {
    setDialogDraft((prev) => ({
      ...prev,
      filterKind: mapDocumentKind(newValue).filterKind,
    }));
  };

  const updateOpen = (newValue: boolean) => {
    if (newValue) {
      // push so the back button can close the dialog
      setSearchParams((params) => {
        params.set("dialog", "true");
        return params;
      });
      return;
    }

    // apply path: commit the draft, replacing the history entry
    setSearchParams(
      (params) => {
        if (dialogDraft.filterKind === "none") {
          params.delete("filter");
        } else {
          params.set("filter", dialogDraft.filterKind);
        }

        params.delete("books");
        dialogDraft.bookFilter.forEach((b) => params.append("books", b));

        params.delete("dialog");
        return params;
      },
      { replace: true },
    );

    setDialogDraft({ filterKind: "none", bookFilter: [] });
  };

  return {
    state: {
      searchString: searchQueryString,
      searchResultKind: filterAndSearch.searchResultKind,
      bookFilter: booksQueryString,
      dialogState: {
        filterKind: dialogDraft.filterKind,
        bookFilter: dialogDraft.bookFilter,
        dialogOpen,
      },
    },
    updateBookFilter,
    updateSearchString,
    updateFilterKind,
    updateOpen,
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
   * true when there are filters applied (derived from the applied URL state)
   */
  hasFiltersApplied: boolean;
  /**
   * Action updating the search string. Writes the URL immediately.
   * @param newValue the new search value
   */
  updateSearchString: (newValue: string) => void;
  /**
   * Action updating the dialog filter kind. Writes the local draft only; the
   * URL is updated when the dialog is applied.
   * @param filterKind the new filter kind
   */
  updateFilterKind: (filterKind: string) => void;
  /**
   * Sets the set of books the dialog searches in. Writes the local draft only;
   * the URL is updated when the dialog is applied.
   * @param bookIds the new set of book ids. Empty disables the filter.
   */
  updateBookFilter: (bookIds: string[]) => void;
  /**
   * Sets the open flag. Opening pushes a history entry; closing commits the draft.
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
   * The current search string (applied value from the URL)
   */
  searchString: string;
  /**
   * Filter values for the data hook. Derived from the applied `filterKind`.
   */
  searchResultKind: SearchResultKind[];
  /**
   * Applied set of books to run the search in (derived from the URL)
   */
  bookFilter: string[];
  /**
   * Dialog state: the local draft filter kind and book filter, plus the open
   * flag derived from the URL
   */
  dialogState: IDialogState;
}

/**
 * dialog filter kind
 */
type FilterKindType = "book" | "recipe" | "none";

interface IDialogState {
  /**
   * Document filter kind for the dialog UI
   */
  filterKind: FilterKindType;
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
 * Local draft of the dialog edits, committed to the URL on apply. Same shape as
 * the exposed dialog state without the open flag.
 */
type IDialogDraft = Omit<IDialogState, "dialogOpen">;
