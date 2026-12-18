import { useAuth0 } from '@auth0/auth0-react'
import AccountCircleOutlined from '@mui/icons-material/AccountCircleOutlined'
import { Alert, AppBar, Avatar, Box, Button, Container, IconButton, Menu, MenuItem, Stack, Toolbar, Typography } from '@mui/material'
import { useIsFetching, useIsMutating, useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, Navigate, Route, Routes, useLocation, useMatch, useNavigate } from 'react-router-dom'
import { brand } from '../brand'
import { AccountSettings } from '../features/account/AccountSettings'
import { useDisplayName } from '../features/account/useDisplayName'
import { InvitationAccountGate } from '../features/invitations/InvitationAccountGate'
import { InvitationSignIn } from '../features/invitations/InvitationSignIn'
import { clearInvitation, consumeInvitationSwitch, getInvitation } from '../features/invitations/invitationToken'
import { OrganizationPage } from '../features/organizations/OrganizationPage'
import { OrganizationHome } from '../features/organizations/OrganizationHome'
import { OrganizationNavigation } from '../features/organizations/OrganizationNavigation'
import { OrganizationSwitcher } from '../features/organizations/OrganizationSwitcher'
import { Organizations } from '../features/organizations/Organizations'
import { SsoSignIn } from '../features/organizations/SsoSignIn'
import { ApiError, createApi } from '../shared/api'
import { TransitionLoading } from '../shared/TransitionLoading'
import { notifySessionSwitch, watchSessionSwitch } from '../shared/sessionSwitch'
import { clearVerifiedHandoff, getVerifiedHandoff, type VerifiedHandoff } from '../features/onboarding/verificationHandoff'

export function App() {
  const { isLoading, isAuthenticated, error, getAccessTokenSilently, loginWithRedirect, logout, user } = useAuth0()
  const location = useLocation()
  const navigate = useNavigate()
  const organizationRoute = useMatch('/organizations/:organizationId/*')
  const [signInError, setSignInError] = useState(false)
  const [signupRestartError, setSignupRestartError] = useState(false)
  const [authTransition, setAuthTransition] = useState<'signin' | 'signup' | null>(null)
  const [waitingForVerification, setWaitingForVerification] = useState(false)
  const [onboardingTransition, setOnboardingTransition] = useState(false)
  const [invitationTransition, setInvitationTransition] = useState(false)
  const [signedOutElsewhere, setSignedOutElsewhere] = useState(false)
  const [sessionCoordinationError, setSessionCoordinationError] = useState(false)
  const [accountMenu, setAccountMenu] = useState<HTMLElement | null>(null)
  const [verificationHandoff, setVerificationHandoff] = useState<VerifiedHandoff | null | 'invalid'>(() => {
    try { return getVerifiedHandoff() } catch { return 'invalid' }
  })
  const [handoffError, setHandoffError] = useState(false)
  const [handoffAttempt, setHandoffAttempt] = useState(0)
  const handoffStarted = useRef(false)
  const signupRestartStarted = useRef(false)
  useEffect(() => {
    if (location.pathname === '/' && consumeInvitationSwitch())
      void navigate('/invitations/accept', { replace: true })
  }, [location.pathname, navigate])
  const queryClient = useQueryClient()
  useEffect(() => {
    if (!verificationHandoff || verificationHandoff === 'invalid' || isLoading || error || handoffStarted.current) return
    if (isAuthenticated && !user?.sub) return
    handoffStarted.current = true
    void (async () => {
      try {
        if (isAuthenticated && user?.sub === verificationHandoff.subject) {
          clearVerifiedHandoff()
          setVerificationHandoff(null)
          return
        }
        const returnTo = verificationHandoff.invitation
          ? '/invitations/accept?verification=complete' : '/?verification=complete'
        if (isAuthenticated) {
          notifySessionSwitch()
          queryClient.clear()
          await logout({ logoutParams: { returnTo: window.location.origin } })
        } else {
          await loginWithRedirect({
            appState: { returnTo },
            authorizationParams: { login_hint: verificationHandoff.email },
          })
        }
      } catch {
        setHandoffError(true)
      }
    })()
  }, [error, handoffAttempt, isAuthenticated, isLoading, loginWithRedirect, logout, queryClient, user?.sub, verificationHandoff])
  useEffect(() => {
    try {
      return watchSessionSwitch(() => {
        clearInvitation()
        queryClient.clear()
        setSignedOutElsewhere(true)
      }, () => setSessionCoordinationError(true))
    } catch {
      queueMicrotask(() => setSessionCoordinationError(true))
    }
  }, [queryClient])
  const profileFetching = useIsFetching({ queryKey: ['profile', user?.sub], exact: true }) > 0
  const selectedKey = ['organizations', user?.sub, 'selected', organizationRoute?.params.organizationId]
  const selectedFetching = useIsFetching({ queryKey: selectedKey, exact: true }) > 0
  const creatingOrganization = useIsMutating({ mutationKey: ['organization-create', user?.sub], exact: true }) > 0
  const acceptingInvitation = useIsMutating({ mutationKey: ['invitation-accept', user?.sub], exact: true }) > 0
  const api = useMemo(() => createApi(async () => {
    const token = await getAccessTokenSilently({ timeoutInSeconds: 10 })
    if (!token) throw new ApiError(401, undefined, 'Unable to obtain an API access token')
    return token
  }), [getAccessTokenSilently])
  const profileState = user?.sub ? queryClient.getQueryState(['profile', user.sub]) : undefined
  const displayNameQuery = useDisplayName(api, user?.sub,
    isAuthenticated && !signedOutElsewhere && !verificationHandoff &&
    (!!organizationRoute || !!profileState?.data))

  const restartSignup = location.pathname === '/' && new URLSearchParams(location.search).get('signup') === 'restart'
  useEffect(() => {
    if (isLoading || error || !restartSignup || isAuthenticated || signupRestartStarted.current) return
    signupRestartStarted.current = true
    void loginWithRedirect({ appState: { returnTo: '/' }, authorizationParams: { screen_hint: 'signup' } })
      .catch(() => setSignupRestartError(true))
  }, [error, isAuthenticated, isLoading, loginWithRedirect, restartSignup])

  if (isLoading) return <TransitionLoading label="Getting things ready" />
  if (error) return <Container sx={{ py: 6 }}><Alert severity="error">{error.message}</Alert></Container>
  if (verificationHandoff === 'invalid') return (
    <Container component="main" maxWidth="sm" sx={{ py: 6 }}>
      <Alert severity="error">Unable to read the verification result. Open your verification email again.</Alert>
    </Container>
  )
  if (verificationHandoff && isAuthenticated && !user?.sub)
    return <Container sx={{ py: 6 }}><Alert severity="error">Your authenticated identity has no subject.</Alert></Container>
  if (verificationHandoff && handoffError) return (
    <Container component="main" maxWidth="sm" sx={{ py: 6 }}>
      <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
        <Alert severity="error">Unable to continue with the verified account. Please try again.</Alert>
        <Button onClick={() => { handoffStarted.current = false; setHandoffError(false); setHandoffAttempt(value => value + 1) }}>Try again</Button>
      </Stack>
    </Container>
  )
  if (verificationHandoff) return <TransitionLoading label="Continuing with your verified account" />
  if (signedOutElsewhere) return (
    <Box sx={{ minHeight: '100vh', bgcolor: 'background.default', py: { xs: 6, sm: 9 } }}>
      <Container maxWidth="sm">
        <Box component="main" sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: { xs: 3, sm: 5 } }}>
          <Stack spacing={3} sx={{ alignItems: 'flex-start' }}>
            <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
              <Box component="img" src={brand.markUrl} alt="" sx={{ width: 36, height: 36 }} />
              <Typography variant="h6">{brand.name}</Typography>
            </Stack>
            <Typography component="h1" variant="h4">You've been signed out</Typography>
            <Typography>A sign-in with another account was started. Sign in to continue.</Typography>
            {signInError && <Alert severity="error">Unable to start sign-in. Please try again.</Alert>}
            <Button variant="contained" onClick={() => {
              setSignInError(false)
              void loginWithRedirect({ appState: { returnTo: '/' }, authorizationParams: { prompt: 'login' } })
                .catch(() => setSignInError(true))
            }}>Sign in</Button>
          </Stack>
        </Box>
      </Container>
    </Box>
  )

  const returnTo = location.pathname === '/invitations/accept' || location.pathname === '/create-organization' || location.pathname === '/account' ||
    /^\/organizations\/[^/]+(?:\/manage)?$/.test(location.pathname) ? location.pathname : '/'
  const displayName = displayNameQuery.profile.data?.displayName
  const avatarName = displayName?.trim() || user?.name?.trim() || user?.email?.trim()
  const profileLoading = (location.pathname === '/' || location.pathname === '/account') && isAuthenticated && !!user?.sub &&
    (profileFetching || !profileState || profileState.status === 'pending')
  const initialProfileLoading = (location.pathname === '/' || location.pathname === '/account') && isAuthenticated && !!user?.sub &&
    (!profileState || profileState.status === 'pending')
  const selectedState = queryClient.getQueryState(selectedKey)
  const organizationLoading = !!organizationRoute && isAuthenticated && !!user?.sub &&
    (selectedFetching || !selectedState || selectedState.status === 'pending')
  const unverifiedInvitation = returnTo === '/invitations/accept' && user?.email_verified !== true
  const verificationSignIn = location.pathname === '/' && new URLSearchParams(location.search).get('verification') === 'complete'
  const unverifiedOnboarding = location.pathname === '/' && !verificationSignIn && user?.email_verified === false &&
    profileState?.error instanceof ApiError && profileState.error.problemType === 'urn:identity:errors:user-inaccessible'
  const isRestartingSignup = restartSignup && !isAuthenticated && !signupRestartError
  const fullPageTransition = initialProfileLoading || onboardingTransition || invitationTransition ||
    (returnTo === '/invitations/accept' && acceptingInvitation)
  const signInAfterVerification = async () => {
    setSignInError(false)
    setAuthTransition('signin')
    try {
      await loginWithRedirect({ appState: { returnTo: '/?verification=complete' } })
    } catch {
      setSignInError(true)
    } finally {
      setAuthTransition(null)
    }
  }
  const startAuthorization = async (signup: boolean) => {
    setSignInError(false)
    setAuthTransition(signup ? 'signup' : 'signin')
    try {
      await loginWithRedirect({
        appState: { returnTo },
        ...(signup ? { authorizationParams: { screen_hint: 'signup' } } : {}),
      })
    } catch {
      setSignInError(true)
    } finally {
      setAuthTransition(null)
    }
  }
  if (isRestartingSignup) return <TransitionLoading label="Starting signup" />
  if (authTransition) return <TransitionLoading label={authTransition === 'signup' ? 'Starting signup' : 'Opening sign-in'} />

  return (
    <Box sx={{ minHeight: '100vh', bgcolor: 'background.default' }}>
      {!fullPageTransition && <AppBar position="static" color="transparent" elevation={0} sx={{ bgcolor: 'background.paper', borderBottom: 1, borderColor: 'divider' }}>
        <Container maxWidth="md">
          <Toolbar disableGutters sx={{ minHeight: { xs: 72, sm: 80 } }}>
            <Box component={Link} to="/" aria-label={`${brand.name} home`} sx={{ display: 'flex', alignItems: 'center', gap: 1.5, minWidth: 0, color: 'text.primary', textDecoration: 'none' }}>
              <Box component="img" src={brand.markUrl} alt="" sx={{ display: 'block', width: 36, height: 36, flexShrink: 0 }} />
              <Typography component="span" sx={{ fontSize: { xs: '1.1rem', sm: '1.25rem' }, fontWeight: 700, letterSpacing: '-0.035em' }}>{brand.name}</Typography>
            </Box>
            {isAuthenticated && user?.sub && organizationRoute?.params.organizationId &&
              <OrganizationSwitcher api={api} subject={user.sub} organizationId={organizationRoute.params.organizationId} />}
            <Box sx={{ flexGrow: 1 }} />
            {isAuthenticated && !waitingForVerification && !profileLoading && !organizationLoading &&
              !creatingOrganization && !acceptingInvitation && !unverifiedInvitation && !unverifiedOnboarding && <>
                <IconButton aria-label="Account menu" aria-haspopup="menu" aria-expanded={Boolean(accountMenu)}
                  onClick={(event) => setAccountMenu(event.currentTarget)}>
                  {avatarName ? <Avatar sx={{ width: 32, height: 32 }}>{Array.from(avatarName.trim())[0]?.toUpperCase()}</Avatar>
                    : <AccountCircleOutlined />}
                </IconButton>
                <Menu anchorEl={accountMenu} open={Boolean(accountMenu)} onClose={() => setAccountMenu(null)}>
                  <MenuItem component={Link} to="/account" onClick={() => setAccountMenu(null)}>Account settings</MenuItem>
                  <MenuItem onClick={() => {
                    setAccountMenu(null)
                    clearInvitation()
                    queryClient.clear()
                    void logout({ logoutParams: { returnTo: window.location.origin } })
                  }}>Sign out</MenuItem>
                </Menu>
              </>}
          </Toolbar>
        </Container>
      </AppBar>}
      <Box sx={{ display: 'flex', minHeight: 'calc(100vh - 80px)' }}>
      {!fullPageTransition && isAuthenticated && user?.sub && organizationRoute?.params.organizationId &&
        <OrganizationNavigation api={api} subject={user.sub} organizationId={organizationRoute.params.organizationId} />}
      <Container component="div" role={fullPageTransition ? undefined : 'main'} maxWidth={fullPageTransition ? false : 'md'}
        sx={{ px: fullPageTransition ? '0 !important' : { xs: 2, sm: 3 }, py: fullPageTransition ? 0 : { xs: 3, sm: 7 } }}>
        <Box sx={fullPageTransition ? { minWidth: 0 } : { bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: { xs: 2, sm: 5 }, minWidth: 0 }}>
          {verificationSignIn && getInvitation() ? <Navigate to="/invitations/accept?verification=complete" replace /> : verificationSignIn && !isAuthenticated ? (
            <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
              <Typography component="h1" variant="h4">Continue to sign in</Typography>
              <Typography>Sign in to continue setting up your account.</Typography>
              <Typography color="text.secondary">Have an invitation? Open the invitation email again to join your organization.</Typography>
              {signInError && <Alert severity="error">Unable to start sign-in. Please try again.</Alert>}
              <Button variant="contained" onClick={() => void signInAfterVerification()}>Sign in</Button>
            </Stack>
          ) : !isAuthenticated && returnTo === '/invitations/accept' ? <InvitationSignIn />
            : !isAuthenticated && location.pathname === '/sso' ? <SsoSignIn /> : !isAuthenticated ? (
            <Stack spacing={3} sx={{ alignItems: 'flex-start', maxWidth: 620 }}>
              <Typography component="h1" variant="h4" sx={{ fontSize: { xs: '2rem', sm: '2.75rem' }, lineHeight: 1.15, letterSpacing: '-0.04em' }}>
                {returnTo === '/invitations/accept' ? "You've been invited" : `Welcome to ${brand.name}`}
              </Typography>
              <Typography sx={{ color: 'text.secondary', fontSize: '1.125rem', maxWidth: 480 }}>
                {returnTo === '/invitations/accept'
                  ? 'Use the email address that received this invitation. Sign in if you already have an account, or create one.'
                  : returnTo === '/create-organization' ? 'Sign in or create an account to set up your organization.' : 'Sign in to access your organizations.'}
              </Typography>
              {signupRestartError && <Alert severity="error">Unable to start signup. Please try again.</Alert>}
              {signInError && <Alert severity="error">Unable to continue. Please try again.</Alert>}
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ width: { xs: '100%', sm: 'auto' }, pt: 1 }}>
                <Button variant="contained" size="large" onClick={() => void startAuthorization(false)}>Sign in</Button>
                <Button variant="outlined" size="large" onClick={() => void startAuthorization(true)}>Create account</Button>
                <Button component={Link} to="/sso" size="large">Sign in with SSO</Button>
              </Stack>
            </Stack>
          ) : !user?.sub ? <Alert severity="error">Your authenticated identity has no subject.</Alert> : (
            <>
            {sessionCoordinationError && <Alert severity="warning">This browser cannot notify other tabs when accounts change.</Alert>}
            {restartSignup && <Alert severity="error">Unable to start signup. Sign out and try again.</Alert>}
            <Routes>
              <Route path="/" element={<>
                {verificationSignIn && !getInvitation() && <Alert severity="info" sx={{ mb: 2 }}>
                  If you were invited to an organization, return to your invitation tab or reopen the invitation email to continue.
                </Alert>}
                <Organizations api={api} subject={user.sub} email={user.email} emailVerified={user.email_verified} verificationContinued={verificationSignIn} autoSelect={!new URLSearchParams(location.search).has('select')} onVerificationWaitChange={setWaitingForVerification} onOnboardingTransitionChange={setOnboardingTransition} />
              </>} />
              <Route path="/account" element={<AccountSettings api={api} subject={user.sub} email={user.email}
                onVerificationWaitChange={setWaitingForVerification} signOut={async () => {
                  clearInvitation()
                  queryClient.clear()
                  await logout({ logoutParams: { returnTo: window.location.origin } })
                }} />} />
              <Route path="/organizations/:organizationId" element={<OrganizationHome api={api} subject={user.sub} />} />
              <Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject={user.sub} />} />
              <Route path="/create-organization" element={<Organizations api={api} subject={user.sub} email={user.email}
                emailVerified={user.email_verified} createRequested onVerificationWaitChange={setWaitingForVerification}
                onOnboardingTransitionChange={setOnboardingTransition} />} />
              <Route path="/invitations/accept" element={<InvitationAccountGate api={api} subject={user.sub} email={user.email} emailVerified={user.email_verified} onTransitionChange={setInvitationTransition} />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Routes>
            </>
          )}
        </Box>
      </Container>
      </Box>
    </Box>
  )
}
