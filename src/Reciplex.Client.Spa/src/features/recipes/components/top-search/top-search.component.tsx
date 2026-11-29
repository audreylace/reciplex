import CircularProgress from "@mui/material/CircularProgress";
import IconButton from "@mui/material/IconButton";
import InputAdornment from "@mui/material/InputAdornment";
import Paper from "@mui/material/Paper";
import TextField from "@mui/material/TextField";
import SearchIcon from "@mui/icons-material/Search";
import Autocomplete from "@mui/material/Autocomplete";
import { useNavigate } from "react-router";
import { useState } from "react";
import useMediaQuery from "@mui/material/useMediaQuery";
import { useTheme } from "@mui/material/styles";
import { useRecipeAndBookSearch } from "../../hooks/useSearchPageData.hook";
import { makeViewRecipeBookPath, makeViewRecipePath } from "../../route-utils";
import ErrorIcon from "@mui/icons-material/Error";
import Box from "@mui/material/Box";

/** search bar on book and recipe pages */
export function TopSearch() {
  const navigate = useNavigate();
  const [input, setInput] = useState<string>("");
  const theme = useTheme();
  const isSmall = useMediaQuery(theme.breakpoints.down("sm"));
  const {
    isLoading: searchLoading,
    data: searchData,
    isError,
  } = useRecipeAndBookSearch({
    searchString: input,
    disable: isSmall || !input,
  });

  if (isSmall) {
    return (
      <IconButton
        size="large"
        aria-label="search"
        onClick={() => {
          navigate("/search");
        }}
        color="inherit"
      >
        <SearchIcon fontSize="medium" />
      </IconButton>
    );
  }

  return (
    <Box sx={{ p: 1 }}>
      <Paper sx={{ minWidth: "20em", p: 1 }}>
        <Autocomplete
          freeSolo
          options={searchData}
          loading={searchLoading}
          clearOnBlur
          blurOnSelect
          clearOnEscape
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
          onInputChange={(_, newValue) => setInput(newValue)}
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
                        {searchLoading ? (
                          <CircularProgress
                            size="1.6em"
                            aria-label="Loading..."
                          />
                        ) : isError ? (
                          <ErrorIcon />
                        ) : (
                          <IconButton
                            type="button"
                            aria-label="search"
                            onClick={() => {
                              if (input) {
                                navigate(
                                  "/search?q=" + encodeURIComponent(input),
                                );
                              } else {
                                navigate("/search");
                              }
                            }}
                          >
                            <SearchIcon fontSize="medium" />
                          </IconButton>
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
