import { NavLink, useNavigate } from "react-router";
import styles from "./app-navigation.module.css";
import type { PropsWithChildren } from "react";
import { useSignInNavigate } from "../../../auth/hooks/useSignInNavigate.hook";
import Slide from "@mui/material/Slide";
import AppBar from "@mui/material/AppBar";
import Typography from "@mui/material/Typography";
import Toolbar from "@mui/material/Toolbar";
import Button from "@mui/material/Button";
import Box from "@mui/material/Box";
import IconButton from "@mui/material/IconButton";
import AccountCircle from "@mui/icons-material/AccountCircle";
import { makeBookListPath } from "../../../recipes/route-utils";
import useScrollTrigger from "@mui/material/useScrollTrigger";
import { MaybeRenderInvisible } from "../maybe-render-invisible/maybe-render-invisible.component";
import { TopSearch } from "../../../recipes/components/top-search/top-search.component";

export function AppNavigation({
  children,
  fixed,
  invisible,
  removeLinks,
  removeGrow,
  showSearch = true,
}: IAppNavigationProps) {
  const navigate = useNavigate();

  const signInNavigate = useSignInNavigate()[1];

  const trigger = useScrollTrigger({
    target: window,
  });

  return (
    <MaybeRenderInvisible invisible={invisible}>
      <Slide appear={false} direction="down" in={!trigger}>
        <AppBar position={fixed ? "fixed" : "static"}>
          <Toolbar>
            <Box className={styles.mainText}>
              <Typography variant="h6" component="div" sx={{ mr: 3 }}>
                <Button
                  onClick={() => navigate("/")}
                  sx={{
                    color: "white",
                    display: "block",
                    textDecoration: "none",
                  }}
                >
                  <Typography variant="subtitle1">Reciplex</Typography>
                </Button>
              </Typography>
            </Box>
            {!removeLinks && (
              <NavLink to={makeBookListPath()} className={styles.navLink}>
                <Typography variant="subtitle1">Books</Typography>
              </NavLink>
            )}
            {children}
            {!removeGrow && <Box sx={{ flex: "1 0 auto" }}></Box>}
            {showSearch && <TopSearch />}
            <IconButton
              size="large"
              aria-label="account of current user"
              onClick={() => {
                signInNavigate();
              }}
              color="inherit"
            >
              <AccountCircle />
            </IconButton>
          </Toolbar>
        </AppBar>
      </Slide>
    </MaybeRenderInvisible>
  );
}

export interface IAppNavigationProps extends PropsWithChildren {
  fixed?: boolean;
  invisible?: boolean;
  removeLinks?: boolean;
  removeGrow?: boolean;
  /**
   * show the search box next to the login icon. Defaults to true.
   */
  showSearch?: boolean;
}
