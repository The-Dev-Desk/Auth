import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { useInvitationPreparation } from './useInvitationPreparation'

export function InvitationSignIn() {
  const { loginWithRedirect } = useAuth0()
  const [redirecting, setRedirecting] = useState(false)
  const [signInError, setSignInError] = useState(false)
  const started = useRef(false)
  const preparation = useInvitationPreparation()
  const email = preparation.data?.email
  const status = preparation.data?.accountStatus
  const ssoConnection = preparation.data && 'ssoConnection' in preparation.data ? preparation.data.ssoConnection : undefined
  useEffect(() => {
    if (!email || (status !== 'existing' && status !== 'new') || started.current) return
    started.current = true
    setRedirecting(true)
    void loginWithRedirect({
      appState: { returnTo: '/invitations/accept' },
      authorizationParams: {
        login_hint: email,
        ...(status === 'new' ? { screen_hint: 'signup' } : {}),
        'ext-invitation': status,
      },
    }).catch(() => { setSignInError(true); setRedirecting(false) })
  }, [email, loginWithRedirect, status])

  const start = async (signup: boolean, connection?: string) => {
    setSignInError(false)
    setRedirecting(true)
    try {
      await loginWithRedirect({
        appState: { returnTo: '/invitations/accept' },
        authorizationParams: {
          ...(email ? { login_hint: email } : {}),
          ...(signup ? { screen_hint: 'signup' } : {}),
          ...(status === 'accepted' ? { prompt: 'login' } : {}),
          ...(connection ? { connection } : {}),
        },
      })
    } catch {
      setSignInError(true)
      setRedirecting(false)
    }
  }

  if (preparation.isPending || redirecting || (email && (status === 'existing' || status === 'new') && !signInError))
    return <TransitionLoading label="Preparing your invitation" />
  if (preparation.error instanceof Error && preparation.error.message === 'invitation-unavailable')
    return <Alert severity="error">This invitation is unavailable. Ask the organization for a new invitation. <Link to="/">Home</Link></Alert>
  if (status === 'accepted') return (
    <Stack spacing={3} sx={{ alignItems: 'flex-start', maxWidth: 620 }}>
      <Typography component="h1" variant="h4">Invitation already accepted</Typography>
      <Typography>Sign in with the account that accepted this invitation to continue.</Typography>
      {signInError && <Alert severity="error">Unable to continue. Please try again.</Alert>}
      {ssoConnection && <Button variant="contained" size="large" onClick={() => void start(false, ssoConnection)}>Sign in with SSO</Button>}
      <Button variant="contained" size="large" onClick={() => void start(false)}>Sign in</Button>
    </Stack>
  )
  return (
    <Stack spacing={3} sx={{ alignItems: 'flex-start', maxWidth: 620 }}>
      <Typography component="h1" variant="h4">You’ve been invited</Typography>
      <Typography>Use the email address that received this invitation. Sign in if you already have an account, or create one.</Typography>
      {preparation.isError && <Alert severity="warning">We couldn’t check your invitation right now. You can try signing in or creating an account; the invitation will be checked before joining.</Alert>}
      {signInError && <Alert severity="error">Unable to continue. Please try again.</Alert>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
        {ssoConnection && <Button variant="contained" size="large" onClick={() => void start(false, ssoConnection)}>Sign in with SSO</Button>}
        <Button variant="contained" size="large" onClick={() => void start(false)}>Sign in</Button>
        <Button variant="outlined" size="large" onClick={() => void start(true)}>Create account</Button>
      </Stack>
    </Stack>
  )
}
