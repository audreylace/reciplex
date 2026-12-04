import Avatar from "@mui/material/Avatar";
import Box from "@mui/material/Box";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import styles from "./top-search-result-layout.module.css";
import type { StandardCSSProperties } from "@mui/system/styleFunctionSx";

/**
 * Base layout for a single search result in the top search component
 */
export function TopSearchResultLayout({
  name,
  shortDescription,
  letter,
  color,
}: ITopSearchResultLayout) {
  return (
    <Box sx={{ width: "100%" }}>
      <Stack
        direction={"row"}
        sx={{
          alignItems: "center",
          maxWidth: "100%",
          width: "100%",
          overflow: "hidden",
        }}
        spacing={2}
      >
        <Box>
          <Avatar sx={{ bgcolor: color, width: "36px", height: "36px" }}>
            {letter}
          </Avatar>
        </Box>
        <Box sx={{ flexShrink: "1", minWidth: 0 }}>
          <Typography
            variant="h5"
            component="div"
            className={styles.clampText2l}
            sx={{ fontWeight: 400 }}
          >
            {name}
          </Typography>
          <Typography
            variant="body2"
            component="div"
            className={styles.clampText2l}
            sx={{
              color: "text.secondary",
            }}
          >
            {shortDescription}
          </Typography>
        </Box>
      </Stack>
    </Box>
  );
}

/**
 * Properties for `<TopSearchResultLayout />`
 */
export interface ITopSearchResultLayout {
  /**
   * Name of the result
   */
  name: string;
  /**
   * Description of the result
   */
  shortDescription: string;
  /**
   * The letter to put in the avatar
   */
  letter: string;
  /**
   * The color of the avatar
   */
  color: StandardCSSProperties["backgroundColor"] | undefined;
}
