import InputAdornment from "@mui/material/InputAdornment";
import Paper from "@mui/material/Paper";
import TextField from "@mui/material/TextField";
import Autocomplete from "@mui/material/Autocomplete";
import { useNavigate } from "react-router";
import { useState } from "react";
import useMediaQuery from "@mui/material/useMediaQuery";
import { useTheme } from "@mui/material/styles";
import { useRecipeAndBookSearch } from "../../hooks/useRecipeAndBookSearch.hook";
import { makeViewRecipeBookPath, makeViewRecipePath } from "../../route-utils";
import ErrorIcon from "@mui/icons-material/Error";
import Box from "@mui/material/Box";
import { SearchIconButton } from "./search-icon-button.component";
import { TopSearchResultCard } from "./top-search-result-card.component";
import { useActiveUserKey } from "../../../auth/hooks/useActiveUser.hook";
import { useNeedChallengeQuery } from "../../../auth/hooks/useNeedChallengeQuery.hook";
import { useSearchEnabledQuery } from "../../hooks/useSearchEnabledQuery.hook";

/**
 * Search bar on book and recipe pages
 */
export function TopSearch() {
  const navigate = useNavigate();
  const userKey = useActiveUserKey();
  const challengeQuery = useNeedChallengeQuery();
  const [searchValue, setSearchValue] = useState<string>("");
  const theme = useTheme();
  const isSmall = useMediaQuery(theme.breakpoints.down("sm"));
  const isAuthenticated = challengeQuery.isSuccess && !challengeQuery.data;
  const searchEnabledQuery = useSearchEnabledQuery();
  const searchEnabled = searchEnabledQuery.data === true;
  const {
    isLoading: searchLoading,
    data: searchData,
    isError,
  } = useRecipeAndBookSearch({
    searchString: searchValue,
    disable:
      isSmall || !searchValue || !userKey || !isAuthenticated || !searchEnabled,
  });

  if (!userKey || !isAuthenticated || !searchEnabled) {
    return null;
  }

  if (isSmall) {
    return <SearchIconButton />;
  }

  return (
    <Box sx={{ p: 1 }}>
      <Paper sx={{ minWidth: "20em", p: 1 }}>
        <Autocomplete
          renderOption={(props, option) => {
            return (
              <li {...props}>
                <TopSearchResultCard data={option} />
              </li>
            );
          }}
          freeSolo
          options={searchData}
          loading={searchLoading}
          clearOnBlur
          blurOnSelect
          clearOnEscape
          filterOptions={(x) => x}
          onChange={(_, value) => {
            if (value && typeof value === "string") {
              navigate("/search?q=" + encodeURIComponent(value));
            }

            if (value && typeof value === "object") {
              if (value.kind === "book") {
                navigate(makeViewRecipeBookPath(value.book.id));
              }

              if (value.kind === "recipe") {
                navigate(
                  makeViewRecipePath(value.book.id, value.recipe.recipeKey),
                );
              }
            }
          }}
          onInputChange={(_, newValue) => setSearchValue(newValue)}
          getOptionLabel={(option) =>
            typeof option === "string"
              ? option
              : option.kind === "recipe"
                ? option.recipe.name
                : option.book.name
          }
          getOptionKey={(option) =>
            typeof option === "string"
              ? "string_" + option
              : "document_" + option.renderKey
          }
          renderInput={(params) => (
            <TextField
              {...params}
              label="Search"
              variant="outlined"
              size="small"
              slotProps={{
                ...params.slotProps,
                htmlInput: {
                  ...params.slotProps.htmlInput,
                  maxLength: 100,
                },
                input: {
                  ...params.slotProps.input,
                  endAdornment: (
                    <>
                      <InputAdornment position="end">
                        {isError ? (
                          <ErrorIcon />
                        ) : (
                          <SearchIconButton searchString={searchValue} />
                        )}
                      </InputAdornment>
                      {params.slotProps.input.endAdornment}
                    </>
                  ),
                },
              }}
            />
          )}
        />
      </Paper>
    </Box>
  );
}
