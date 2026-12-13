import { AppNavigation } from "../../../core/components/app-navigation/app-navigation.component";
import {
  BookLayoutCrumbs,
  type IBookLayoutCrumbsProps,
} from "../book-layout-crumb/book-layout-crumbs.component";
import { TopSearch } from "../top-search/top-search.component";

/**
 * Customized version of the application layout bar for the recipe
 * feature.
 * @param props component properties
 */
export function BookLayoutNavigationBar(props: IBookLayoutCrumbsProps) {
  return (
    <>
      <AppNavigation
        fixed
        removeLinks
        removeGrow
        beforeLoginIcon={<TopSearch />}
      >
        <BookLayoutCrumbs {...props} />
      </AppNavigation>
      <AppNavigation
        invisible
        removeLinks
        removeGrow
        beforeLoginIcon={<TopSearch />}
      >
        <BookLayoutCrumbs {...props} />
      </AppNavigation>
    </>
  );
}
