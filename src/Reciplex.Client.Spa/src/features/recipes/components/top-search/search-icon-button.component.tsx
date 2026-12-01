import IconButton from "@mui/material/IconButton";
import SearchIcon from "@mui/icons-material/Search";
import { useNavigate } from "react-router";

/**
 * Button for navigating to the search page
 */
export function SearchIconButton({ searchString }: ISearchIconButtonProps) {
  const navigate = useNavigate();
  return (
    <IconButton
      type="button"
      aria-label="search"
      onClick={() => {
        if (searchString) {
          navigate("/search?q=" + encodeURIComponent(searchString));
        } else {
          navigate("/search");
        }
      }}
    >
      <SearchIcon fontSize="medium" />
    </IconButton>
  );
}

/**
 * Properties for the `<SearchIconButton />` component
 */
export interface ISearchIconButtonProps {
  /**
   * The search string
   */
  searchString?: string;
}
