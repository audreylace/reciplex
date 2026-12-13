import { SearchPageBody } from "./search-page-body.component";
import { AuthenticatedRouteGuard } from "../../../auth/components/authenticated-route-guard/authenticated-route-guard.component";

/**
 * Root component of the page used to search for recipes and books.
 */
export function SearchPage() {
  return (
    <AuthenticatedRouteGuard>
      <SearchPageBody />
    </AuthenticatedRouteGuard>
  );
}
