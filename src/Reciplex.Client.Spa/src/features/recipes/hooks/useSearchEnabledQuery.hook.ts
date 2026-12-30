import { useQuery } from "@tanstack/react-query";
import { useActiveUserKey } from "../../auth/hooks/useActiveUser.hook";
import { useNeedChallengeQuery } from "../../auth/hooks/useNeedChallengeQuery.hook";
import { useRecipeStoreContext } from "./useRecipeStoreContext.hook";
import { searchEnabledQueryKey } from "../utils/recipe-queries/recipe-query-key-factory";

/**
 * hook for checking whether the search feature is enabled. See `IUseSearchEnabledQueryArgs` for hook arguments.
 * @param args hook arguments
 * @returns query result
 */
export function useSearchEnabledQuery(args?: IUseSearchEnabledQueryArgs) {
  const userKey = useActiveUserKey();
  const challengeQuery = useNeedChallengeQuery();
  const recipeStore = useRecipeStoreContext();
  const isAuthenticated = challengeQuery.isSuccess && !challengeQuery.data;

  const isEnabled = !args?.disable && !!userKey && isAuthenticated;
  return useQuery({
    queryKey: searchEnabledQueryKey(userKey ?? ""),
    enabled: isEnabled,
    queryFn: async () => {
      if (!isEnabled) {
        throw Error("query is not enabled");
      }
      return await recipeStore.isSearchEnabled(userKey);
    },
  });
}

/**
 * args for `useSearchEnabledQuery`
 */
export interface IUseSearchEnabledQueryArgs {
  /**
   * set to true to disable the query. By default the query is enabled
   */
  disable?: boolean;
}
