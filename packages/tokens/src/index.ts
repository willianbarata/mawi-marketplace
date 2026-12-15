/**
 * Tokens de design da marca MAWI (docs/50 §3), únicos para web (MUI) e app (React Native).
 * Paleta provisória até a identidade visual da marca (F0-PR-01).
 */
export const colors = {
  brand: { main: '#5B2EFF', dark: '#3D17C9', light: '#8C6BFF', contrast: '#FFFFFF' },
  accent: { main: '#FF6A3D', dark: '#D94E24', light: '#FF9573', contrast: '#FFFFFF' },
  success: '#1E9E5A',
  warning: '#E8A317',
  danger: '#D63A3A',
  info: '#2F7FE0',
  text: { primary: '#1B1830', secondary: '#5D5A72', disabled: '#A3A1B3', inverse: '#FFFFFF' },
  surface: { background: '#F7F6FB', paper: '#FFFFFF', muted: '#EFEDF6', border: '#E2DFEE' },
  dark: {
    text: { primary: '#F2F0FA', secondary: '#B9B5CC' },
    surface: { background: '#121020', paper: '#1C192E', muted: '#26223B', border: '#36314F' },
  },
  /** Cor por vertical (abas da home). */
  vertical: { delivery: '#FF6A3D', stores: '#5B2EFF', classifieds: '#1E9E5A' },
} as const;

export const spacing = { xxs: 2, xs: 4, sm: 8, md: 12, lg: 16, xl: 24, xxl: 32, xxxl: 48 } as const;

export const radius = { sm: 6, md: 10, lg: 16, pill: 999 } as const;

export const typography = {
  fontFamily: 'Inter, "Segoe UI", Roboto, system-ui, sans-serif',
  size: { xs: 12, sm: 14, md: 16, lg: 18, xl: 22, xxl: 28, display: 36 },
  weight: { regular: '400', medium: '500', semibold: '600', bold: '700' },
} as const;

/** Alvo mínimo de toque (acessibilidade, docs/50 §3). */
export const minTouchTarget = 44;

export type Vertical = keyof typeof colors.vertical;
