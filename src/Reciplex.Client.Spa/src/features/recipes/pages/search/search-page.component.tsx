import { SearchPageBody } from "./search-page-body.component";
import { AuthenticatedRouteGuard } from "../../../auth/components/authenticated-route-guard/authenticated-route-guard.component";

/**
 * Page used to search for recipes and books
 */
export function SearchPage() {
  return (
    <AuthenticatedRouteGuard>
      <SearchPageBody />
    </AuthenticatedRouteGuard>
  );
}
