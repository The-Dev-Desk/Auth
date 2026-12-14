import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useState } from 'react'

export function VerifyEmail({ returnTo }: { returnTo: string }) {
  const { getAccessTokenSilently, getIdTokenClaims, loginWithRedirect, user } = useAuth0()
  const [checking, setChecking] = useState(false)
  const [message, setMessage] = useState('')

  const checkVerification = async () => {
    setChecking(true)
    setMessage('')
    try {
      await getAccessTokenSilently({ cacheMode: 'off' })
      const claims = await getIdTokenClaims()
      if (claims?.email_verified !== true) {
        setMessage(claims?.email_verified === false
          ? 'Your email is not verified yet. Open the verification email and try again.'
          : 'We could not confirm your email verification. Sign in again and retry.')
      }
    } catch {
      setMessage('We could not check your verification. Try again or sign in again.')
    } finally {
      setChecking(false)
    }
  }

  const signInAgain = async () => {
    setMessage('')
    try {
      await loginWithRedirect({ appState: { returnTo }, authorizationParams: { prompt: 'login' } })
    } catch {
      setMessage('Unable to start sign-in. Please try again.')
    }
  }

  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start', maxWidth: 620 }}>
      <Typography component="h1" variant="h4">Verify your email</Typography>
      <Typography>
        Before continuing, verify {user?.email ? <strong>{user.email}</strong> : 'your email address'} using the verification email.
      </Typography>
      <Typography color="text.secondary">
        Check your spam folder if you do not see it. If you need another verification email, contact your administrator.
      </Typography>
      {message && <Alert severity="warning">{message}</Alert>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
        <Button variant="contained" disabled={checking} onClick={() => void checkVerification()}>
          {checking ? 'Checking…' : "I've verified my email"}
        </Button>
        <Button disabled={checking} onClick={() => void signInAgain()}>Sign in again</Button>
      </Stack>
    </Stack>
  )
}
