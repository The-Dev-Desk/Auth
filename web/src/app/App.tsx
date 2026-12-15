import { useAuth0 } from '@auth0/auth0-react'
import { Alert, AppBar, Box, Button, CircularProgress, Container, Stack, Toolbar, Typography } from '@mui/material'
import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { brand } from '../brand'
import { AccountDeletion } from '../features/account/AccountDeletion'
import { AcceptInvitation } from '../features/invitations/AcceptInvitation'
import { clearInvitation } from '../features/invitations/invitationToken'
import { OrganizationPage } from '../features/organizations/OrganizationPage'
import { Organizations } from '../features/organizations/Organizations'
import { ApiError, createApi } from '../shared/api'

export function App() {
  const { isLoading, isAuthenticated, error, getAccessTokenSilently, loginWithRedirect, logout, user } = useAuth0()
  const location = useLocation()
  const [signInError, setSignInError] = useState(false)
  const [signupRestartError, setSignupRestartError] = useState(false)
  const [waitingForVerification, setWaitingForVerification] = useState(false)
  const signupRestartStarted = useRef(false)
  const queryClient = useQueryClient()
  const api = useMemo(() => createApi(async () => {
    const token = await getAccessTokenSilently({ timeoutInSeconds: 10 })
    if (!token) throw new ApiError(401, undefined, 'Unable to obtain an API access token')
    return token
  }), [getAccessTokenSilently])

  const restartSignup = location.pathname === '/' && new URLSearchParams(location.search).get('signup') === 'restart'
  useEffect(() => {
    if (isLoading || error || !restartSignup || isAuthenticated || signupRestartStarted.current) return
    signupRestartStarted.current = true
    void loginWithRedirect({ appState: { returnTo: '/' }, authorizationParams: { screen_hint: 'signup' } })
      .catch(() => setSignupRestartError(true))
  }, [error, isAuthenticated, isLoading, loginWithRedirect, restartSignup])

  if (isLoading) return <Container sx={{ py: 6 }}><CircularProgress aria-label="Loading" /></Container>
  if (error) return <Container sx={{ py: 6 }}><Alert severity="error">{error.message}</Alert></Container>

  const returnTo = location.pathname === '/invitations/accept' ? location.pathname : '/'
  const verificationSignIn = location.pathname === '/' && new URLSearchParams(location.search).get('verification') === 'complete'
  const isRestartingSignup = restartSignup && !isAuthenticated && !signupRestartError
  const signInAfterVerification = async () => {
    setSignInError(false)
    try {
      await loginWithRedirect({ appState: { returnTo: '/?verification=complete' } })
    } catch {
      setSignInError(true)
    }
  }
  return (
    <Box sx={{ minHeight: '100vh', bgcolor: 'background.default' }}>
      <AppBar position="static" color="transparent" elevation={0} sx={{ bgcolor: 'background.paper', borderBottom: 1, borderColor: 'divider' }}>
        <Container maxWidth="md">
          <Toolbar disableGutters sx={{ minHeight: { xs: 72, sm: 80 } }}>
            <Box component={Link} to="/" aria-label={`${brand.name} home`} sx={{ flexGrow: 1, display: 'flex', alignItems: 'center', gap: 1.5, minWidth: 0, color: 'text.primary', textDecoration: 'none' }}>
              <Box component="img" src={brand.markUrl} alt="" sx={{ display: 'block', width: 36, height: 36, flexShrink: 0 }} />
              <Typography component="span" sx={{ fontSize: { xs: '1.1rem', sm: '1.25rem' }, fontWeight: 700, letterSpacing: '-0.035em' }}>{brand.name}</Typography>
            </Box>
            {isAuthenticated && !waitingForVerification && <Button color="primary" onClick={() => {
              clearInvitation()
              queryClient.clear()
              void logout({ logoutParams: { returnTo: window.location.origin } })
            }}>Sign out</Button>}
          </Toolbar>
        </Container>
      </AppBar>
      <Container component="main" maxWidth="md" sx={{ px: { xs: 2, sm: 3 }, py: { xs: 3, sm: 7 } }}>
        <Box sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: { xs: 2, sm: 5 }, minWidth: 0 }}>
          {isRestartingSignup ? <CircularProgress aria-label="Starting signup" /> : verificationSignIn && !isAuthenticated ? (
            <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
              <Typography component="h1" variant="h4">Continue to sign in</Typography>
              <Typography>Sign in to continue setting up your account.</Typography>
              {signInError && <Alert severity="error">Unable to start sign-in. Please try again.</Alert>}
              <Button variant="contained" onClick={() => void signInAfterVerification()}>Sign in</Button>
            </Stack>
          ) : !isAuthenticated ? (
            <Stack spacing={3} sx={{ alignItems: 'flex-start', maxWidth: 620 }}>
              <Typography component="h1" variant="h4" sx={{ fontSize: { xs: '2rem', sm: '2.75rem' }, lineHeight: 1.15, letterSpacing: '-0.04em' }}>
                {returnTo === '/invitations/accept' ? "You've been invited" : `Welcome to ${brand.name}`}
              </Typography>
              <Typography sx={{ color: 'text.secondary', fontSize: '1.125rem', maxWidth: 480 }}>
                {returnTo === '/invitations/accept'
                  ? 'Use the email address that received this invitation. Sign in if you already have an account, or create one.'
                  : 'Sign in or create an account to manage your organizations.'}
              </Typography>
              {signupRestartError && <Alert severity="error">Unable to start signup. Please try again.</Alert>}
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ width: { xs: '100%', sm: 'auto' }, pt: 1 }}>
                <Button variant="contained" size="large" onClick={() => void loginWithRedirect({ appState: { returnTo } })}>Sign in</Button>
                <Button variant="outlined" size="large" onClick={() => void loginWithRedirect({ appState: { returnTo }, authorizationParams: { screen_hint: 'signup' } })}>Create account</Button>
              </Stack>
            </Stack>
          ) : !user?.sub ? <Alert severity="error">Your authenticated identity has no subject.</Alert> : (
            <>
            {restartSignup && <Alert severity="error">Unable to start signup. Sign out and try again.</Alert>}
            <Routes>
              <Route path="/" element={<>
                <Organizations api={api} subject={user.sub} email={user.email} emailVerified={user.email_verified} verificationContinued={verificationSignIn} onVerificationWaitChange={setWaitingForVerification} />
                <AccountDeletion api={api} subject={user.sub} signOut={async () => {
                  clearInvitation()
                  queryClient.clear()
                  await logout({ logoutParams: { returnTo: window.location.origin } })
                }} />
              </>} />
              <Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject={user.sub} />} />
              <Route path="/invitations/accept" element={<AcceptInvitation api={api} subject={user.sub} email={user.email} emailVerified={user.email_verified} />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Routes>
            </>
          )}
        </Box>
      </Container>
    </Box>
  )
}
