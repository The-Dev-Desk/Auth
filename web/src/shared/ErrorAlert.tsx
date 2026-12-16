import { Alert, Button, Stack } from '@mui/material'
import { useAuth0 } from '@auth0/auth0-react'
import { useEffect, useState } from 'react'
import { useLocation } from 'react-router-dom'
import { ApiError, isEmailNotVerified, isSessionError } from './api'

export function ErrorAlert({ error, onRetry, loginHint }: { error: unknown; onRetry?: () => void; loginHint?: string }) {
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
        ...(mfa || loginHint ? {
          authorizationParams: {
            ...(mfa ? { prompt: 'login' as const } : {}),
            ...(loginHint ? { login_hint: loginHint } : {}),
          },
        } : {}),
      })
    } catch {
      setRedirectError(true)
    }
  }

  if (error instanceof ApiError && error.status === 429)
    return <RateLimitAlert key={error.retryAt ?? 'unknown'} retryAt={error.retryAt} onRetry={onRetry} />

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

function RateLimitAlert({ retryAt, onRetry }: { retryAt?: number; onRetry?: () => void }) {
  const [now, setNow] = useState(Date.now)
  const seconds = retryAt === undefined ? undefined : Math.max(0, Math.ceil((retryAt - now) / 1000))
  useEffect(() => {
    if (retryAt === undefined) return
    let timer: ReturnType<typeof setTimeout> | undefined
    const update = () => {
      const current = Date.now()
      if (current >= retryAt) setNow(current)
      else timer = setTimeout(update, Math.min(retryAt - current, 2_147_483_647))
    }
    update()
    return () => clearTimeout(timer)
  }, [retryAt])
  return (
    <Alert severity="error">
      <Stack spacing={1}>
        <span>{seconds === undefined ? 'Too many requests. Please wait before trying again.'
          : seconds > 0 && retryAt !== undefined ? `Too many requests. Please try again after ${new Date(retryAt).toLocaleTimeString()}.` : 'You can try again now.'}</span>
        {onRetry && <Button type="button" disabled={seconds !== undefined && seconds > 0} onClick={onRetry}>Try again</Button>}
      </Stack>
    </Alert>
  )
}
