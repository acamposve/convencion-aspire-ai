import AppBar from '@mui/material/AppBar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import IconButton from '@mui/material/IconButton';
import Menu from '@mui/material/Menu';
import MenuItem from '@mui/material/MenuItem';
import Toolbar from '@mui/material/Toolbar';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import useMediaQuery from '@mui/material/useMediaQuery';
import { useTheme } from '@mui/material/styles';
import AccountCircleIcon from '@mui/icons-material/AccountCircle';
import BusinessIcon from '@mui/icons-material/Business';
import { Fragment, useEffect, useState, type ReactNode } from 'react';
import { Link as RouterLink, useLocation } from 'react-router-dom';
import { useSession } from '../features/auth/SessionProvider';
import { useCapabilities } from '../features/auth/useCapabilities';
import { useServices } from '../services';
import { shortId } from '../lib/format';
import { NAV_GROUPS, PORTAL_ENTRY, navHelpId } from '../lib/navigation';
import { LoadingScreen } from './LoadingScreen';

/**
 * Text that is available to a screen reader but not drawn on the screen.
 *
 * The menu entries carry their description this way instead of relying on the tooltip being open: a
 * keyboard or screen-reader user gets the sentence on focus, without hovering anything (#136).
 */
const visuallyHidden = {
  position: 'absolute',
  width: 1,
  height: 1,
  padding: 0,
  margin: -1,
  overflow: 'hidden',
  clip: 'rect(0 0 0 0)',
  whiteSpace: 'nowrap',
  border: 0,
} as const;

/**
 * The application shell shared by every authenticated screen.
 *
 * The navigation shows only the sections the caller holds a capability for. The company indicator is
 * fed by `/me` (the authoritative session) and the company's name by `/companies/{id}`; if the name
 * cannot be read, the id is shown rather than an invented label.
 */
export function AppShell({ children }: { children: ReactNode }) {
  const { me, signOut } = useSession();
  const { has } = useCapabilities();
  const { api } = useServices();
  const theme = useTheme();
  const compact = useMediaQuery(theme.breakpoints.down('md'));
  const location = useLocation();
  const [companyName, setCompanyName] = useState<string | null>(null);
  const [menuAnchor, setMenuAnchor] = useState<HTMLElement | null>(null);

  const companyId = me?.companyId ?? null;

  useEffect(() => {
    if (companyId === null) {
      setCompanyName(null);
      return;
    }

    let cancelled = false;
    setCompanyName(`Empresa ${shortId(companyId)}`);

    void api
      .getCompany(companyId)
      .then((company) => {
        if (!cancelled) {
          setCompanyName(company.name);
        }
      })
      .catch(() => {
        // The fallback label is already displayed; a missing company name is not a session failure.
      });

    return () => {
      cancelled = true;
    };
  }, [api, companyId]);

  if (!me) {
    return <LoadingScreen label="Cargando sesión…" />;
  }

  const displayName = me.displayName ?? me.email;
  const companyLabel = companyId === null ? 'Sin empresa' : (companyName ?? `Empresa ${shortId(companyId)}`);
  const visible = NAV_GROUPS.map((group) => ({
    ...group,
    items: group.items.filter((item) => has(item.capability)),
  })).filter((group) => group.items.length > 0);

  return (
    <Box
      data-layout={compact ? 'compact' : 'wide'}
      sx={{ minHeight: '100vh', display: 'flex', flexDirection: 'column', bgcolor: 'background.default' }}
    >
      <a className="skip-link" href="#contenido">
        Saltar al contenido
      </a>

      <AppBar position="sticky" elevation={0}>
        <Toolbar sx={{ gap: 1, px: { xs: 1.5, sm: 3 }, flexWrap: 'wrap' }}>
          <Button
            component={RouterLink}
            to="/"
            color="inherit"
            aria-label="Convenciones, ir al inicio"
            sx={{ px: 0.5, minWidth: 0 }}
          >
            <Typography variant="h6" component="span" sx={{ fontWeight: 700 }}>
              Convenciones
            </Typography>
          </Button>

          <Box
            component="nav"
            aria-label="Secciones"
            sx={{ display: 'flex', alignItems: 'center', gap: 0.5, flexWrap: 'wrap' }}
          >
            {visible.map((group, index) => (
              <Fragment key={group.key}>
                {index > 0 ? (
                  <Divider
                    orientation="vertical"
                    flexItem
                    sx={{ borderColor: 'rgba(255,255,255,0.25)', mx: 0.5, my: 1 }}
                  />
                ) : null}
                <Box
                  role="group"
                  aria-label={group.label ?? undefined}
                  sx={{ display: 'flex', gap: 0.5, flexWrap: 'wrap' }}
                >
                  {group.items.map((item) => (
                    <Fragment key={item.to}>
                      <Tooltip title={item.menuHelp} describeChild arrow disableInteractive>
                        <Button
                          component={RouterLink}
                          to={item.to}
                          color="inherit"
                          size="small"
                          aria-current={location.pathname.startsWith(item.to) ? 'page' : undefined}
                          aria-describedby={navHelpId(item.to)}
                          sx={{ textTransform: 'none', opacity: location.pathname.startsWith(item.to) ? 1 : 0.8 }}
                        >
                          {item.label}
                        </Button>
                      </Tooltip>
                      <Box component="span" id={navHelpId(item.to)} sx={visuallyHidden}>
                        {item.menuHelp}
                      </Box>
                    </Fragment>
                  ))}
                </Box>
              </Fragment>
            ))}
            <Divider
              orientation="vertical"
              flexItem
              sx={{ borderColor: 'rgba(255,255,255,0.25)', mx: 0.5, my: 1 }}
            />
            <Tooltip title={PORTAL_ENTRY.menuHelp} describeChild arrow disableInteractive>
              <Button
                component={RouterLink}
                to={PORTAL_ENTRY.to}
                color="inherit"
                size="small"
                aria-describedby={navHelpId(PORTAL_ENTRY.to)}
                sx={{ textTransform: 'none', opacity: 0.8 }}
              >
                {PORTAL_ENTRY.label}
              </Button>
            </Tooltip>
            <Box component="span" id={navHelpId(PORTAL_ENTRY.to)} sx={visuallyHidden}>
              {PORTAL_ENTRY.menuHelp}
            </Box>
          </Box>

          <Box sx={{ flexGrow: 1 }} />

          <Chip
            icon={<BusinessIcon />}
            label={companyLabel}
            variant="outlined"
            size="small"
            sx={{
              color: 'inherit',
              borderColor: 'rgba(255,255,255,0.45)',
              maxWidth: { xs: 150, sm: 300 },
              '& .MuiChip-label': { overflow: 'hidden', textOverflow: 'ellipsis' },
            }}
            aria-label={`Empresa: ${companyLabel}`}
          />

          <IconButton
            color="inherit"
            aria-label={`Cuenta de ${displayName}`}
            aria-controls={menuAnchor ? 'account-menu' : undefined}
            aria-haspopup="true"
            aria-expanded={menuAnchor ? 'true' : undefined}
            onClick={(event) => setMenuAnchor(event.currentTarget)}
          >
            <AccountCircleIcon />
          </IconButton>

          <Menu
            id="account-menu"
            anchorEl={menuAnchor}
            open={menuAnchor !== null}
            onClose={() => setMenuAnchor(null)}
          >
            <MenuItem disabled sx={{ opacity: 1 }}>
              <Box>
                <Typography variant="body2" sx={{ fontWeight: 600 }}>
                  {displayName}
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  {me.email}
                </Typography>
              </Box>
            </MenuItem>
            <Divider />
            <MenuItem
              onClick={() => {
                setMenuAnchor(null);
                void signOut();
              }}
            >
              Cerrar sesión
            </MenuItem>
          </Menu>
        </Toolbar>
      </AppBar>

      <Container
        component="main"
        id="contenido"
        maxWidth="lg"
        className="page-container"
        sx={{ flex: 1, py: { xs: 2, sm: 4 }, px: { xs: 2, sm: 3 } }}
      >
        {children}
      </Container>

      <Box component="footer" sx={{ py: 2, textAlign: 'center' }}>
        <Typography variant="caption" color="text.secondary">
          Convenciones · sesión en memoria · el portal público no usa token
        </Typography>
      </Box>
    </Box>
  );
}
