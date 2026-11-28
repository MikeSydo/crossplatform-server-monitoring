import { createTheme } from '@mui/material/styles';
import { tokens, type ColorTokens } from './tokens';

const createPalette = (t: ColorTokens) => ({
  primary: { main: t.primary, dark: t.primaryDark, contrastText: t.onPrimary },
  success: { main: t.okFg },
  error: { main: t.errFg },
  warning: { main: t.warnFg },
  info: { main: t.infoFg },
  background: { default: t.bg, paper: t.paper },
  text: { primary: t.text, secondary: t.text2 },
  divider: t.divider,
  action: { hover: t.hover, selected: t.selected },
});

export const theme = createTheme({
  cssVariables: { colorSchemeSelector: 'data-color-scheme' },
  colorSchemes: {
    light: { palette: createPalette(tokens.light) },
    dark: { palette: createPalette(tokens.dark) },
  },
  spacing: 4,
  shape: { borderRadius: 6 },
  typography: {
    fontFamily: '"IBM Plex Sans", system-ui, -apple-system, sans-serif',
    fontSize: 14,
    h1: { fontSize: 20, lineHeight: '28px', fontWeight: 600 },
    h2: { fontSize: 16, lineHeight: '24px', fontWeight: 600 },
    subtitle1: { fontSize: 14, lineHeight: '20px', fontWeight: 600 },
    body1: { fontSize: 14, lineHeight: '20px' },
    body2: { fontSize: 13, lineHeight: '18px' },
    caption: { fontSize: 12, lineHeight: '16px' },
    overline: { fontSize: 11, lineHeight: '16px', fontWeight: 600, letterSpacing: '0.06em', textTransform: 'uppercase' },
    button: { textTransform: 'none', fontWeight: 500 },
  },
  components: {
    MuiCssBaseline: {
      styleOverrides: {
        body: {
          fontVariantNumeric: 'tabular-nums',
        },
      },
    },
    MuiPaper: { defaultProps: { variant: 'outlined', elevation: 0 } },
    MuiCard: { defaultProps: { variant: 'outlined', elevation: 0 } },
    MuiAppBar: { defaultProps: { elevation: 0, color: 'inherit', position: 'sticky' } },
    MuiButton: { defaultProps: { disableElevation: true } },
    MuiChip: { styleOverrides: { root: { height: 22, borderRadius: 4, fontWeight: 500 } } },
    MuiTableRow: { styleOverrides: { root: { height: 44 } } },
    MuiTableCell: {
      defaultProps: { size: 'small' },
      styleOverrides: { head: { fontSize: 12, fontWeight: 600 } },
    },
    MuiToggleButton: { styleOverrides: { root: { textTransform: 'none', paddingInline: 12 } } },
    MuiTooltip: { defaultProps: { enterDelay: 300, describeChild: true } },
    MuiSkeleton: { defaultProps: { animation: 'wave' } },
  },
});
