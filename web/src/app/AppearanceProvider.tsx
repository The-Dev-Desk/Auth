import { CssBaseline } from '@mui/material'
import { createTheme, ThemeProvider } from '@mui/material/styles'
import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { brand } from '../brand'
import { AppearanceContext, type Appearance } from './appearanceContext'

const storageKey = 'identity.appearance'

function readAppearance(): { appearance: Appearance; error: string | null } {
  try {
    const stored = localStorage.getItem(storageKey)
    if (stored === null || stored === 'light' || stored === 'dark')
      return { appearance: stored ?? 'light', error: null }
    return { appearance: 'light', error: 'Your saved appearance could not be recognized. Choose an appearance again.' }
  } catch {
    return { appearance: 'light', error: 'Your saved appearance could not be read from this browser.' }
  }
}

export function AppearanceProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState(readAppearance)
  useEffect(() => {
    const onStorage = (event: StorageEvent) => {
      if (event.key === storageKey || event.key === null) setState(readAppearance())
    }
    window.addEventListener('storage', onStorage)
    return () => window.removeEventListener('storage', onStorage)
  }, [])
  const setAppearance = (appearance: Appearance) => {
    try {
      localStorage.setItem(storageKey, appearance)
      setState({ appearance, error: null })
    } catch {
      setState({ appearance, error: 'Your appearance changed, but this browser could not save it.' })
    }
  }
  const theme = useMemo(() => createTheme({
    palette: state.appearance === 'light' ? { ...brand.palette, mode: 'light' } : {
      mode: 'dark',
      primary: { main: '#A5B4FC', dark: '#818CF8', contrastText: '#111827' },
      secondary: { main: '#7DD3FC' },
      background: { default: '#111521', paper: '#1C2232' },
      text: { primary: '#F8FAFC', secondary: '#CBD5E1' },
      divider: '#465167',
    },
    shape: { borderRadius: 8 },
    typography: {
      fontFamily: 'Inter, "Segoe UI", "Helvetica Neue", Arial, sans-serif',
      h4: { fontWeight: 700 },
      h5: { fontWeight: 600 },
      h6: { fontWeight: 600 },
      body1: { fontSize: '1rem' },
      body2: { fontSize: '1rem' },
      caption: { fontSize: '0.875rem' },
      button: { fontWeight: 600, textTransform: 'none' },
    },
    components: {
      MuiButton: {
        defaultProps: { disableElevation: true },
        styleOverrides: { sizeSmall: { fontSize: '0.875rem' } },
      },
      MuiChip: { styleOverrides: { root: { fontSize: '0.875rem' } } },
      MuiTab: { styleOverrides: { wrapped: { fontSize: '0.875rem' } } },
      MuiTooltip: { styleOverrides: { tooltip: { fontSize: '0.875rem' } } },
      MuiInputLabel: {
        styleOverrides: {
          root: {
            '&.MuiInputLabel-outlined.MuiInputLabel-shrink': {
              transform: 'translate(14px, -9px) scale(0.875)',
              maxWidth: 'calc(114.29% - 32px)',
            },
          },
        },
      },
      MuiOutlinedInput: {
        styleOverrides: { notchedOutline: { '& legend': { fontSize: '0.875em' } } },
      },
      MuiButtonBase: {
        styleOverrides: {
          root: { '&.Mui-focusVisible': { outline: `3px solid ${state.appearance === 'dark' ? '#A5B4FC' : '#3730A3'}`, outlineOffset: 2 } },
        },
      },
      MuiDialog: {
        defaultProps: { fullWidth: true, maxWidth: 'sm' },
        styleOverrides: { paper: { borderRadius: 16, margin: 16, maxHeight: 'calc(100% - 32px)' } },
      },
      MuiDialogTitle: { styleOverrides: { root: { fontWeight: 700, padding: '24px 24px 12px' } } },
      MuiDialogActions: { styleOverrides: { root: { padding: '16px 24px 24px', gap: 8, flexWrap: 'wrap' } } },
    },
  }), [state.appearance])
  return <AppearanceContext.Provider value={{ ...state, setAppearance }}>
    <ThemeProvider theme={theme}><CssBaseline />{children}</ThemeProvider>
  </AppearanceContext.Provider>
}
