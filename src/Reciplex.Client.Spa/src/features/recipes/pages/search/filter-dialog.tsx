import Dialog from "@mui/material/Dialog";
import DialogTitle from "@mui/material/DialogTitle";
import IconButton from "@mui/material/IconButton";
import { useEffect, useMemo, useState } from "react";
import Tune from "@mui/icons-material/Tune";
import useMediaQuery from "@mui/material/useMediaQuery";
import { useTheme } from "@mui/material/styles";
import DialogContent from "@mui/material/DialogContent";
import Button from "@mui/material/Button";
import FormControlLabel from "@mui/material/FormControlLabel";
import FormLabel from "@mui/material/FormLabel";
import FormControl from "@mui/material/FormControl";
import Stack from "@mui/material/Stack";
import Autocomplete from "@mui/material/Autocomplete";
import TextField from "@mui/material/TextField";
import RadioGroup from "@mui/material/RadioGroup";
import Radio from "@mui/material/Radio";
import { useQueries } from "@tanstack/react-query";
import { useActiveUserKey } from "../../../auth/hooks/useActiveUser.hook";
import { useRecipeStoreContext } from "../../hooks/useRecipeStoreContext.hook";
import { recipeBookQueryKey } from "../../utils/recipe-queries/recipe-query-key-factory";
import { LoadingFailedAlert } from "../../../core/components/loading-failed-alert/loading-failed-alert.component";
import { useSearchPageData } from "./useSearchPageData.hook";
import LinearProgress from "@mui/material/LinearProgress";
import Box from "@mui/material/Box";
import Badge from "@mui/material/Badge";

/**
 * Component that opens a search setting filter dialog
 */
export function FilterDialog({
  filterOptions,
  selectedFilterOption,
  onFilterChange,
  selectedBooks,
  onSelectedBooksChange,
  onOpenChange,
  open,
  hasFiltersApplied,
}: IFilterDialogProps) {
  const theme = useTheme();
  const fullScreen = useMediaQuery(theme.breakpoints.down("sm"));
  const [inputValue, setInputValue] = useState("");
  const [searchValue, setSearchValue] = useState("");

  const searchQuery = useSearchPageData({
    searchString: searchValue,
    disable: !open,
    limit: 20,
    searchResultKind: ["book"],
    bookFilter: [],
  });

  // rate limit search requests
  useEffect(() => {
    const handle = setTimeout(() => {
      setSearchValue(inputValue);
    }, 300);

    return () => {
      clearTimeout(handle);
    };
  }, [inputValue]);

  const optionsInList: IAutocompleteOptionType[] = useMemo(() => {
    return searchQuery.data
      .filter((d) => d.kind === "book")
      .map((b) => {
        return { name: b.book.name, documentKey: b.book.id };
      });
  }, [searchQuery.data]);

  const selectedOptionsQuery = useComputeSelectedOptionsList(
    selectedBooks,
    open,
  );

  return (
    <>
      <IconButton
        onClick={() => onOpenChange(true)}
        aria-label="Open search settings"
      >
        {hasFiltersApplied ? (
          <Badge color="secondary" variant="dot">
            <Tune />
          </Badge>
        ) : (
          <Tune />
        )}
      </IconButton>
      <Dialog
        onClose={() => onOpenChange(false)}
        open={open}
        fullScreen={fullScreen}
        maxWidth="sm"
        fullWidth
      >
        <DialogTitle>Search Filters</DialogTitle>
        <DialogContent>
          <Stack spacing={4} sx={{ mt: 2 }}>
            <FormControl component="fieldset" variant="standard">
              <FormLabel component="legend">Include</FormLabel>
              <RadioGroup
                value={selectedFilterOption}
                onChange={(e) => onFilterChange(e.target.value)}
              >
                {filterOptions.map((option) => (
                  <FormControlLabel
                    key={option.id}
                    control={<Radio />}
                    label={option.caption}
                    value={option.id}
                  />
                ))}
              </RadioGroup>
            </FormControl>
            {selectedOptionsQuery.error && <LoadingFailedAlert />}
            <Autocomplete
              multiple
              freeSolo
              loading={selectedOptionsQuery.preloading || searchQuery.isLoading}
              options={optionsInList}
              getOptionLabel={(option) =>
                typeof option === "string" ? option : option.name
              }
              getOptionKey={(option) =>
                typeof option === "string"
                  ? "string_" + option
                  : "document_" + option.documentKey
              }
              value={selectedOptionsQuery.data}
              onInputChange={(_, newInputValue) => {
                setInputValue(newInputValue);
              }}
              onChange={(_event, newValues) => {
                const seen = new Set<string>();
                const newValueIds = [];
                for (const option of newValues) {
                  if (typeof option === "string") {
                    continue;
                  }
                  if (!seen.has(option.documentKey)) {
                    seen.add(option.documentKey);
                    newValueIds.push(option.documentKey);
                  }
                }
                onSelectedBooksChange(newValueIds);
              }}
              fullWidth
              filterOptions={(x) => x}
              renderInput={(params) => (
                <>
                  <Stack direction="row">
                    <TextField {...params} label="Books" />
                  </Stack>

                  <Box
                    sx={{
                      display:
                        selectedOptionsQuery.preloading || searchQuery.isLoading
                          ? "block"
                          : "hidden",
                    }}
                  >
                    <LinearProgress aria-label="Loading…" />
                  </Box>
                </>
              )}
            />
            <Button onClick={() => onOpenChange(false)}>Close</Button>
          </Stack>
        </DialogContent>
      </Dialog>
    </>
  );
}

/**
 * Properties for `<FilterDialog />`
 */
export interface IFilterDialogProps {
  /**
   * The key of the selected option
   */
  selectedFilterOption: string;
  /**
   * Filter options and their status
   */
  filterOptions: IFilterOptions[];
  /**
   * Fired when the option changes
   */
  onFilterChange(newValue: string): void;
  /**
   * Set of selected books to limit book search
   */
  selectedBooks: string[];
  /**
   * Fired when the set of books selected changes
   */
  onSelectedBooksChange(bookIds: string[]): void;
  /**
   * True when the dialog is open
   */
  open: boolean;
  /**
   * Raised when open state is requested to change
   * @param value the new requested value for the dialog
   */
  onOpenChange: (value: boolean) => void;
  /**
   * Set to true when filter options are applied to enable
   * supplemental UI state.
   */
  hasFiltersApplied: boolean;
}

/**
 * Set of filter options for the search dialog
 */
export interface IFilterOptions {
  /**
   * Caption of the filter option
   */
  caption: string;
  /**
   * Unique id identifying the option
   */
  id: string;
}

/**
 * Shape of an autocomplete option
 */
interface IAutocompleteOptionType {
  /**
   * The visible name
   */
  name: string;
  /**
   * The key to back map to the source data
   */
  documentKey: string;
}

/**
 * Return from `useComputeSelectedOptionsList`
 */
interface IUseComputeSelectedOptionsListReturn {
  /**
   * If data is loading
   */
  preloading: boolean;
  /**
   * If an error was hit while loading
   */
  error: boolean;
  /**
   * Loaded data for selected options
   */
  data: IAutocompleteOptionType[];
}

/**
 * Stable array reference is needed for an empty array
 * otherwise the auto-complete input clears out typed in options
 * though in theory the `freeSolo` param should prevent this.
 */
const STABLE_EMPTY_AUTO_OPTION_ARRAY: IAutocompleteOptionType[] = [];

/**
 * Computes the selected book list
 * @param selectedBooks the set of book filters
 * @param enabled if data fetching is enabled
 * @returns the set of selected books
 */
function useComputeSelectedOptionsList(
  selectedBooks: string[],
  enabled: boolean,
): IUseComputeSelectedOptionsListReturn {
  const userKey = useActiveUserKey();
  const store = useRecipeStoreContext();

  const results = useQueries({
    queries: selectedBooks.map((bookId) => ({
      queryKey: recipeBookQueryKey(userKey ?? "", bookId),
      enabled: !!(userKey && store && bookId) && enabled,
      queryFn: async () => {
        if (!userKey || !store) {
          throw new Error(
            "must have a user and store defined to run this query",
          );
        }
        return await store.getRecipeBook(userKey, bookId);
      },
    })),
  });

  if (results.some((result) => result.isError)) {
    return {
      preloading: false,
      error: true,
      data: STABLE_EMPTY_AUTO_OPTION_ARRAY,
    };
  }

  if (results.some((result) => result.isLoading)) {
    return {
      preloading: true,
      error: false,
      data: STABLE_EMPTY_AUTO_OPTION_ARRAY,
    };
  }

  const loadedOptions: IAutocompleteOptionType[] = [];
  for (const query of results) {
    if (query.data) {
      loadedOptions.push({
        name: query.data.name,
        documentKey: query.data.id,
      });
    }
  }
  return {
    preloading: false,
    error: false,
    data:
      loadedOptions.length > 0 ? loadedOptions : STABLE_EMPTY_AUTO_OPTION_ARRAY,
  };
}
