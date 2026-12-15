import { Alert, Button, Stack } from '@mui/material'
import { useAuth0 } from '@auth0/auth0-react'
import { useState } from 'react'
import { useLocation } from 'react-router-dom'
import { ApiError, isEmailNotVerified, isSessionError } from './api'

export function ErrorAlert({ error }: { error: unknown }) {
  const { loginWithRedirect } = useAuth0()
  const { pathname } = useLocation()
  const [redirectError, setRedirectError] = useState(false)
  const mfa = error instanceof ApiError && error.problemType?.endsWith(':mfa-required')
  const verified = isEmailNotVerified(error)
  const session = isSessionError(error)
  const stale = error instanceof ApiError && error.status === 412
  const membershipProtected = error instanceof ApiError && error.problemType?.endsWith(':membership-protected')
  const emailRegistered = error instanceof ApiError && error.problemType?.endsWith(':email-already-registered')
  const signInAgain = async () => {
    setRedirectError(false)
    try {
      await loginWithRedirect({
        appState: { returnTo: pathname },
        ...(mfa ? { authorizationParams: { prompt: 'login' as const } } : {}),
      })
    } catch {
      setRedirectError(true)
    }
  }

  return (
    <Alert severity="error">
      <Stack spacing={1}>
        <span>{emailRegistered ? 'This email is already associated with another account. Sign in using your original account or contact support for help.'
          : stale ? 'This information has changed. Refresh the page and try again.' : membershipProtected
          ? 'The organization owner cannot be removed. Transfer ownership first.'
          : verified ? 'Please verify your email, then try again.' : session
          ? 'Your session could not be refreshed. Sign in again to continue.'
          : error instanceof Error ? error.message : 'Something went wrong.'}</span>
        {(mfa || session) && <Button type="button" onClick={() => void signInAgain()}>{mfa ? 'Sign in again with MFA' : 'Sign in again'}</Button>}
        {redirectError && <span>Unable to start sign-in. Please try again.</span>}
      </Stack>
    </Alert>
  )
}
