import { useId, useState } from "react";
import { NavLink, useNavigate } from "react-router";
import styles from "./app-navigation.module.css";
import type { PropsWithChildren } from "react";
import Slide from "@mui/material/Slide";
import AppBar from "@mui/material/AppBar";
import Typography from "@mui/material/Typography";
import Toolbar from "@mui/material/Toolbar";
import Button from "@mui/material/Button";
import Box from "@mui/material/Box";
import IconButton from "@mui/material/IconButton";
import AccountCircle from "@mui/icons-material/AccountCircle";
import SwitchAccountIcon from "@mui/icons-material/SwitchAccount";
import LogoutIcon from "@mui/icons-material/Logout";
import Menu from "@mui/material/Menu";
import MenuItem from "@mui/material/MenuItem";
import ListItemIcon from "@mui/material/ListItemIcon";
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
  const [accountMenuAnchor, setAccountMenuAnchor] =
    useState<null | HTMLElement>(null);
  const accountMenuId = useId();
  const accountMenuOpen = Boolean(accountMenuAnchor);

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
              aria-label="account menu"
              aria-controls={accountMenuOpen ? accountMenuId : undefined}
              aria-expanded={accountMenuOpen ? "true" : undefined}
              aria-haspopup="true"
              onClick={(event) => {
                setAccountMenuAnchor(event.currentTarget);
              }}
              color="inherit"
            >
              <AccountCircle />
            </IconButton>
            <Menu
              id={accountMenuId}
              anchorEl={accountMenuAnchor}
              open={accountMenuOpen}
              onClose={() => {
                setAccountMenuAnchor(null);
              }}
            >
              <MenuItem
                onClick={() => {
                  setAccountMenuAnchor(null);
                  navigate("/accounts/-/select");
                }}
              >
                <ListItemIcon>
                  <SwitchAccountIcon fontSize="small" />
                </ListItemIcon>
                Select Account
              </MenuItem>
              <MenuItem
                onClick={() => {
                  setAccountMenuAnchor(null);
                  navigate("/accounts/-/sign-out");
                }}
              >
                <ListItemIcon>
                  <LogoutIcon fontSize="small" />
                </ListItemIcon>
                Sign Out
              </MenuItem>
            </Menu>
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
