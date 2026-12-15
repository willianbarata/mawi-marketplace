import { createTheme, type Theme } from '@mui/material/styles';
import { colors, radius, typography } from '@mawi-market/tokens';

/** Tema MUI gerado dos tokens (web). O app usa os mesmos tokens em ui-native. */
export function createMawiTheme(mode: 'light' | 'dark' = 'light'): Theme {
  const dark = mode === 'dark';
  return createTheme({
    palette: {
      mode,
      primary: { main: colors.brand.main, dark: colors.brand.dark, light: colors.brand.light, contrastText: colors.brand.contrast },
      secondary: { main: colors.accent.main, dark: colors.accent.dark, light: colors.accent.light, contrastText: colors.accent.contrast },
      success: { main: colors.success },
      warning: { main: colors.warning },
      error: { main: colors.danger },
      info: { main: colors.info },
      background: dark
        ? { default: colors.dark.surface.background, paper: colors.dark.surface.paper }
        : { default: colors.surface.background, paper: colors.surface.paper },
      text: dark
        ? { primary: colors.dark.text.primary, secondary: colors.dark.text.secondary }
        : { primary: colors.text.primary, secondary: colors.text.secondary },
      divider: dark ? colors.dark.surface.border : colors.surface.border,
    },
    shape: { borderRadius: radius.md },
    typography: { fontFamily: typography.fontFamily, button: { textTransform: 'none', fontWeight: 600 } },
    components: {
      MuiButton: { defaultProps: { disableElevation: true }, styleOverrides: { root: { minHeight: 44 } } },
    },
  });
}
