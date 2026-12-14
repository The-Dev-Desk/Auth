import { CssBaseline } from '@mui/material'
import { createTheme, ThemeProvider } from '@mui/material/styles'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { App } from './app/App'
import { Auth0ProviderWithRouter } from './app/Auth0ProviderWithRouter'
import { brand } from './brand'
import { captureInvitation } from './features/invitations/invitationToken'
import { VerificationResult } from './features/onboarding/VerificationResult'

captureInvitation()
document.title = brand.name
const icon = document.querySelector<HTMLLinkElement>('link[rel="icon"]')
if (icon) icon.href = brand.markUrl

const domain = import.meta.env.VITE_AUTH0_DOMAIN
const clientId = import.meta.env.VITE_AUTH0_CLIENT_ID
const audience = import.meta.env.VITE_AUTH0_AUDIENCE
const root = document.getElementById('root')
const theme = createTheme({
  palette: brand.palette,
  shape: { borderRadius: 8 },
  typography: {
    fontFamily: 'Inter, "Segoe UI", "Helvetica Neue", Arial, sans-serif',
    h4: { fontWeight: 700 },
    h5: { fontWeight: 600 },
    h6: { fontWeight: 600 },
    button: { fontWeight: 600, textTransform: 'none' },
  },
  components: {
    MuiButton: { defaultProps: { disableElevation: true } },
  },
})

if (!root) throw new Error('Application root not found')
if (window.location.pathname === '/email-verification') {
  createRoot(root).render(
    <StrictMode>
      <ThemeProvider theme={theme}>
        <CssBaseline />
        <VerificationResult search={window.location.search} />
      </ThemeProvider>
    </StrictMode>,
  )
} else if (!domain || !clientId || !audience) {
  createRoot(root).render(<p>Missing Auth0 configuration. See the web setup instructions.</p>)
} else {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } },
  })

  createRoot(root).render(
    <StrictMode>
      <BrowserRouter>
        <Auth0ProviderWithRouter domain={domain} clientId={clientId} audience={audience}>
          <QueryClientProvider client={queryClient}>
            <ThemeProvider theme={theme}>
              <CssBaseline />
              <App />
            </ThemeProvider>
          </QueryClientProvider>
        </Auth0ProviderWithRouter>
      </BrowserRouter>
    </StrictMode>,
  )
}
