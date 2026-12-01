import Button from "@mui/material/Button";
import Alert from "@mui/material/Alert";
import { useRefreshPage } from "../../hooks/useRefreshPage.hook";

/**
 * Tells the user that the load failed and gives them an option to refresh the page.
 * Use the `hideRetryButton` property to suppress the refresh button.
 */
export function LoadingFailedAlert({
  show,
  onRetry,
  hideRetryButton,
}: ILoadingFailedAlertProps) {
  const [thisPagePath, refreshPageAction] = useRefreshPage();

  if (show === false) {
    return null;
  }

  return (
    <Alert
      severity="error"
      variant="filled"
      action={
        !hideRetryButton && (
          <Button
            color="inherit"
            size="small"
            href={thisPagePath}
            onClick={onRetry ?? refreshPageAction}
          >
            Retry
          </Button>
        )
      }
    >
      Loading Failed
    </Alert>
  );
}

/**
 * Properties for the `<LoadingFailedAlert />` component
 */
export interface ILoadingFailedAlertProps {
  /**
   * Flag controlling if the banner should render
   */
  show?: boolean | undefined | null;
  /**
   * Optional callback overriding the default action. Invoked when the user clicks the retry button.
   */
  onRetry?: () => void;
  /**
   * Set to true to hide the retry button
   */
  hideRetryButton?: boolean;
}
