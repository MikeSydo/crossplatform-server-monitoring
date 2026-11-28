import {
  AppBar,
  Box,
  Drawer,
  IconButton,
  List,
  ListItem,
  ListItemButton,
  ListItemIcon,
  ListItemText,
  Toolbar,
  Typography,
  useColorScheme,
  useMediaQuery,
  useTheme,
} from '@mui/material';
import { useState } from 'react';
import { Link, NavLink, Outlet, useLocation } from 'react-router';

export function AppShell() {
  const theme = useTheme();
  const isDesktop = useMediaQuery(theme.breakpoints.up('md'));
  const [mobileOpen, setMobileOpen] = useState(false);
  const { mode, setMode } = useColorScheme();
  const location = useLocation();

  const isLight = mode === 'light';
  const toggleTheme = () => {
    setMode(isLight ? 'dark' : 'light');
  };

  const navContent = (
    <Box sx={{ width: isDesktop ? 240 : 280, py: 1.5, px: 1 }}>
      <List component="nav" disablePadding>
        <ListItem disablePadding>
          <ListItemButton
            component={NavLink}
            to="/"
            selected={location.pathname === '/' || (location.pathname.startsWith('/hosts') && !location.pathname.startsWith('/archived'))}
            onClick={() => setMobileOpen(false)}
            sx={{
              borderRadius: 1.5,
              py: 1,
              px: 1.5,
              gap: 1.5,
              '&.Mui-selected': {
                bgcolor: 'action.selected',
                color: 'primary.main',
                fontWeight: 600,
                '&:hover': {
                  bgcolor: 'action.selected',
                },
              },
            }}
          >
            <ListItemIcon sx={{ minWidth: 24, color: 'inherit' }}>
              <svg
                width="18"
                height="18"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.8"
                strokeLinecap="round"
                aria-hidden="true"
              >
                <path d="M3.5 4.5h17v6h-17zM3.5 13.5h17v6h-17zM7 7.5h.5M7 16.5h.5" />
              </svg>
            </ListItemIcon>
            <ListItemText
              primary="Hosts"
              primaryTypographyProps={{
                fontSize: 14,
                fontWeight: location.pathname === '/' || (location.pathname.startsWith('/hosts') && !location.pathname.startsWith('/archived')) ? 600 : 500,
              }}
            />
          </ListItemButton>
        </ListItem>

        <ListItem disablePadding sx={{ mt: 0.5 }}>
          <ListItemButton
            component={NavLink}
            to="/archived"
            selected={location.pathname === '/archived'}
            onClick={() => setMobileOpen(false)}
            sx={{
              borderRadius: 1.5,
              py: 1,
              px: 1.5,
              gap: 1.5,
              '&.Mui-selected': {
                bgcolor: 'action.selected',
                color: 'primary.main',
                fontWeight: 600,
                '&:hover': {
                  bgcolor: 'action.selected',
                },
              },
            }}
          >
            <ListItemIcon sx={{ minWidth: 24, color: 'inherit' }}>
              <svg
                width="18"
                height="18"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.8"
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                <path d="M21 8v13H3V8M1 3h22v5H1zM10 12h4" />
              </svg>
            </ListItemIcon>
            <ListItemText
              primary="Archived"
              primaryTypographyProps={{
                fontSize: 14,
                fontWeight: location.pathname === '/archived' ? 600 : 500,
              }}
            />
          </ListItemButton>
        </ListItem>
      </List>
    </Box>
  );

  return (
    <Box sx={{ display: 'flex', flexDirection: 'column', minHeight: '100vh', bgcolor: 'background.default' }}>
      <AppBar
        position="sticky"
        sx={{
          height: 56,
          justifyContent: 'center',
          bgcolor: 'background.paper',
          borderBottom: 1,
          borderColor: 'divider',
        }}
      >
        <Toolbar sx={{ height: 56, minHeight: '56px !important', px: { xs: 1.5, sm: 2.5 }, gap: 1 }}>
          {!isDesktop && (
            <IconButton
              aria-label="Open navigation"
              onClick={() => setMobileOpen(true)}
              edge="start"
              sx={{ color: 'text.primary', mr: 0.5 }}
            >
              <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round">
                <path d="M4 6.5h16M4 12h16M4 17.5h16" />
              </svg>
            </IconButton>
          )}

          <Box
            component={Link}
            to="/"
            sx={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: 1.25,
              textDecoration: 'none',
              color: 'text.primary',
            }}
          >
            <Box
              sx={{
                width: 26,
                height: 26,
                borderRadius: '6px',
                bgcolor: 'primary.main',
                display: 'inline-flex',
                alignItems: 'center',
                justifyContent: 'center',
                flexShrink: 0,
              }}
            >
              <svg
                width="17"
                height="17"
                viewBox="0 0 24 24"
                fill="none"
                stroke="#FFFFFF"
                strokeWidth="2.2"
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                <path d="M3 12h4l2.5-6 5 12 2.5-6h4" />
              </svg>
            </Box>
            <Typography variant="body1" component="span" sx={{ fontWeight: 600, fontSize: 15 }}>
              Server Monitoring
            </Typography>
          </Box>

          <Box sx={{ flex: 1 }} />

          <IconButton
            onClick={toggleTheme}
            aria-label={isLight ? 'Switch to dark theme' : 'Switch to light theme'}
            title={isLight ? 'Switch to dark theme' : 'Switch to light theme'}
            sx={{ color: 'text.secondary' }}
          >
            {isLight ? (
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                <path d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z" />
              </svg>
            ) : (
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round">
                <circle cx="12" cy="12" r="4" />
                <path d="M12 2.5v2M12 19.5v2M4.6 4.6L6 6M18 18l1.4 1.4M2.5 12h2M19.5 12h2M4.6 19.4L6 18M18 6l1.4-1.4" />
              </svg>
            )}
          </IconButton>
        </Toolbar>
      </AppBar>

      <Box sx={{ display: 'flex', flex: 1 }}>
        {isDesktop ? (
          <Box
            component="aside"
            sx={{
              width: 240,
              flexShrink: 0,
              bgcolor: 'background.paper',
              borderRight: 1,
              borderColor: 'divider',
            }}
          >
            {navContent}
          </Box>
        ) : (
          <Drawer
            anchor="left"
            open={mobileOpen}
            onClose={() => setMobileOpen(false)}
            ModalProps={{ keepMounted: true }}
            PaperProps={{ sx: { bgcolor: 'background.paper' } }}
          >
            {navContent}
          </Drawer>
        )}

        <Box component="main" sx={{ flex: 1, p: { xs: 2, sm: 3 }, minWidth: 0 }}>
          <Outlet />
        </Box>
      </Box>
    </Box>
  );
}
