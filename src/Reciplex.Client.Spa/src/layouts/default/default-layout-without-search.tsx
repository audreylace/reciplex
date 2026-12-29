import { DefaultLayoutShell } from "./default-layout-shell";

/**
 * Default application layout without the navigation search box.
 */
export function DefaultLayoutWithoutSearch() {
  return <DefaultLayoutShell showSearch={false} />;
}
