import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useSignOutClient } from "./useSignOutClient.hook";
import { useActiveUser } from "./useActiveUser.hook";
import {
  accountListAuthQueryKey,
  challengeAuthQueryKey,
} from "../utils/auth-query-key-factory";

/**
 * mutation for triggering a sign out action
 * @returns the mutation
 */
export function useSignOutMutation() {
  const signOutClient = useSignOutClient();
  const queryClient = useQueryClient();

  const resetUser = useActiveUser((s) => s.reset);

  return useMutation({
    mutationFn: () => signOutClient.signOutAsync(),
    onSuccess: () => {
      queryClient.setQueryData(accountListAuthQueryKey(), []);
      queryClient.setQueryData(challengeAuthQueryKey(), true);
      resetUser(); // clear json in local storage
    },
  });
}
