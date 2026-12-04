import type { TaggedSearchDataUnionType } from "../../hooks/useRecipeAndBookSearch.hook";
import { red, purple } from "@mui/material/colors";
import { TopSearchResultLayout } from "./top-search-result-layout.component";

/**
 * Renders a search result in the top search field
 */
export function TopSearchResultCard({ data }: ITopSearchResultCardProps) {
  if (data.kind === "book") {
    return (
      <TopSearchResultLayout
        name={data.book.name}
        shortDescription={data.book.shortDescription}
        color={purple[300]}
        letter="B"
      />
    );
  }

  if (data.kind === "recipe") {
    return (
      <TopSearchResultLayout
        name={data.recipe.name}
        shortDescription={data.recipe.shortDescription}
        color={red[500]}
        letter="R"
      />
    );
  }

  return null;
}

/**
 * Properties for `<TopSearchResultCard />`
 */
export interface ITopSearchResultCardProps {
  /**
   * the data to render
   */
  data: TaggedSearchDataUnionType;
}
