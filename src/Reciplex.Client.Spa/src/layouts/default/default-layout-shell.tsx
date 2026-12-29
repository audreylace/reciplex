import { Outlet } from "react-router";
import { AppNavigation } from "../../features/core/components/app-navigation/app-navigation.component";
import { NavigationInProgressIndicatorComponent } from "../../features/core/components/navigation-in-progress-indicator/navigation-in-progress-indicator.component";

/**
 * Shared default layout shell with configurable navigation search.
 * @param props component properties
 */
export function DefaultLayoutShell({ showSearch }: IDefaultLayoutShellProps) {
  return (
    <>
      <AppNavigation fixed showSearch={showSearch} />
      <AppNavigation invisible showSearch={showSearch} />
      <NavigationInProgressIndicatorComponent />
      <main className="pageMain">
        <Outlet />
      </main>
    </>
  );
}

/**
 * Properties for `<DefaultLayoutShell />`
 */
interface IDefaultLayoutShellProps {
  /**
   * whether to show the search box in the navigation bar
   */
  showSearch: boolean;
}
