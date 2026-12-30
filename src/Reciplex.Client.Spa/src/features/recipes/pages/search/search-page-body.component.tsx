import Stack from "@mui/material/Stack";
import { SearchField } from "./search-field.component";
import Typography from "@mui/material/Typography";
import Box from "@mui/material/Box";
import { BrowserTitle } from "../../../core/components/browser-title/browser-title.component";
import { FilterDialog } from "./filter-dialog";
import { useRecipeAndBookSearch } from "../../hooks/useRecipeAndBookSearch.hook";
import { useSearchEnabledQuery } from "../../hooks/useSearchEnabledQuery.hook";
import { usePageSearchState } from "./usePageSearchState.hook";
import { ResultMapper } from "./result-mapper.component";
import Button from "@mui/material/Button";
import { LoadingFailedAlert } from "../../../core/components/loading-failed-alert/loading-failed-alert.component";
import { LoadingIndicator } from "../../../core/components/loading-indicator/loading-indicator.component";

/**
 * Search page body used to search for recipes and books.
 * @see `<SearchPage />` at `./search-page.component.tsx`
 */
export function SearchPageBody() {
  const {
    state,
    hasFiltersApplied,
    updateSearchString,
    updateFilterKind,
    updateBookFilter,
    updateOpen,
  } = usePageSearchState();

  const searchEnabledQuery = useSearchEnabledQuery();
  const searchEnabled = searchEnabledQuery.data === true;

  const title = state.searchString
    ? `${state.searchString} - Search`
    : "Search";

  const {
    isLoading: searchLoading,
    data: searchData,
    fetchNextPage,
    fetchingNextPage,
    fetchingNextPageError,
    isError,
  } = useRecipeAndBookSearch({
    searchString: state.searchString,
    searchResultKind: state.searchResultKind,
    bookFilter: state.bookFilter,
    disable: !searchEnabled,
  });

  if (searchEnabledQuery.isPending) {
    return <LoadingIndicator />;
  }

  if (!searchEnabled) {
    return (
      <>
        <BrowserTitle title="Search unavailable" />
        <Box sx={{ textAlign: "center", p: 2 }}>
          <Typography>Search is currently unavailable.</Typography>
        </Box>
      </>
    );
  }

  return (
    <>
      <BrowserTitle title={title} />
      <Stack spacing={2}>
        <SearchField
          value={state.searchString}
          onChange={updateSearchString}
          loading={searchLoading}
          settingsDialog={
            <FilterDialog
              hasFiltersApplied={hasFiltersApplied}
              open={state.dialogState.dialogOpen}
              selectedFilterOption={state.dialogState.filterKind}
              selectedBooks={state.dialogState.bookFilter}
              filterOptions={radioFilterOptions}
              onOpenChange={updateOpen}
              onSelectedBooksChange={updateBookFilter}
              onFilterChange={updateFilterKind}
            />
          }
        />
        {isError && <LoadingFailedAlert />}
        {searchData.map((result) => (
          <ResultMapper data={result} key={result.renderKey} />
        ))}
        {state.searchString &&
          searchData &&
          searchData.length < 1 &&
          !searchLoading && (
            <Box sx={{ textAlign: "center", p: 2 }}>
              <Typography variant="h5">No results</Typography>
            </Box>
          )}
      </Stack>
      {fetchingNextPageError && <LoadingFailedAlert hideRetryButton />}
      {fetchNextPage && (
        <Stack sx={{ my: 4 }}>
          <Button
            variant="outlined"
            onClick={() => fetchNextPage()}
            loading={fetchingNextPage}
          >
            {fetchingNextPage ? "loading..." : "Load More"}
          </Button>
        </Stack>
      )}
    </>
  );
}

/**
 * Filter radio options for the dialog
 */
const radioFilterOptions = [
  {
    caption: "All",
    id: "none",
  },
  {
    caption: "Books",
    id: "book",
  },
  {
    caption: "Recipes",
    id: "recipe",
  },
];
