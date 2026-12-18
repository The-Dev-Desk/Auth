import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, isSessionError, retryTime } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { clearInvitation, getInvitation } from '../invitations/invitationToken'

const automaticRequestKey = 'identity.verification-email-request'

export function VerificationHelp({ action, signup = false, invitation = false, email }: {
  action: string; signup?: boolean; invitation?: boolean; email?: string
}) {
  const { getAccessTokenSilently, logout, user } = useAuth0()
  const managedConfigured = import.meta.env.VITE_MANAGED_VERIFICATION_ENABLED === 'true'
  const capability = useQuery({
    queryKey: ['managed-verification-capability', user?.sub],
    enabled: managedConfigured,
    retry: false,
    queryFn: async () => {
      const token = await getAccessTokenSilently({ timeoutInSeconds: 10 })
      if (!token) throw new ApiError(401, undefined, 'Missing access token')
      const response = await fetch('/v1/capabilities', {
        headers: { Authorization: `Bearer ${token}` }, cache: 'no-store', credentials: 'omit', redirect: 'error',
      })
      if (response.status === 401) throw new ApiError(401, undefined, 'Session expired')
      if (!response.ok) throw new Error('Unable to check verification availability')
      const result: { managedVerification?: unknown } = await response.json()
      if (typeof result.managedVerification !== 'boolean') throw new Error('Invalid capabilities response')
      return result.managedVerification
    },
  })
  const managedVerification = managedConfigured && !capability.isError && capability.data === true
  const queryClient = useQueryClient()
  const [resending, setResending] = useState(false)
  const [restarting, setRestarting] = useState(false)
  const [restartError, setRestartError] = useState(false)
  const [resendMessage, setResendMessage] = useState('')
  const [resendError, setResendError] = useState(false)
  const [sessionError, setSessionError] = useState<unknown>(null)
  const [retryAt, setRetryAt] = useState<number>()
  const [now, setNow] = useState(() => Date.now())
  const automaticStarted = useRef(false)

  useEffect(() => {
    if (!retryAt) return
    const timer = window.setInterval(() => {
      const current = Date.now()
      setNow(current)
      if (current >= retryAt) window.clearInterval(timer)
    }, 1000)
    return () => window.clearInterval(timer)
  }, [retryAt])

  const secondsRemaining = retryAt ? Math.max(0, Math.ceil((retryAt - now) / 1000)) : 0

  const resend = useCallback(async (automatic = false) => {
    if (!managedVerification) return
    setResending(true)
    setResendMessage('')
    setRetryAt(undefined)
    setSessionError(null)
    let accepted = false
    try {
      const token = await getAccessTokenSilently({ timeoutInSeconds: 10 })
      if (!token) throw new ApiError(401, undefined, 'Missing access token')
      const response = await fetch('/v1/me/verification-handoff', {
        method: 'POST',
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
        body: JSON.stringify({ invitation: invitation ? getInvitation() : null }),
        cache: 'no-store',
        credentials: 'omit',
        redirect: 'error',
      })
      if (response.status === 401) throw new ApiError(401, undefined, 'Session expired')
      if (response.status !== 202) {
        setResendError(true)
        if (response.status === 429) {
          setNow(Date.now())
          setRetryAt(retryTime(response))
        }
        setResendMessage(response.status === 429
          ? 'Please wait before requesting another verification email.'
          : response.status === 503
            ? 'Verification email requests are currently unavailable. Please try again later or contact support.'
            : 'Unable to request a verification email. Please try again later.')
      } else {
        accepted = true
        setRetryAt(undefined)
        setResendError(false)
        setResendMessage('Your request was accepted. Email delivery is not guaranteed; check your inbox and spam folder.')
      }
    } catch (error) {
      if (isSessionError(error)) {
        setSessionError(error)
      } else {
        setResendError(true)
        setResendMessage('Unable to request a verification email. Please try again later.')
      }
    } finally {
      if (automatic && !accepted) {
        try {
          sessionStorage.removeItem(automaticRequestKey)
        } catch {
          setResendError(true)
          setResendMessage('Unable to access browser storage. Please allow storage and try again.')
        }
      }
      setResending(false)
    }
  }, [getAccessTokenSilently, invitation, managedVerification])

  useEffect(() => {
    if (!managedVerification || (!signup && !invitation) || !user?.sub || automaticStarted.current) return
    automaticStarted.current = true
    try {
      const context = JSON.stringify([user.sub, invitation ? getInvitation() : null])
      const previous = sessionStorage.getItem(automaticRequestKey)
      if (previous) {
        const saved: unknown = JSON.parse(previous)
        if (saved && typeof saved === 'object' && 'context' in saved && saved.context === context &&
            'expires' in saved && typeof saved.expires === 'number' && saved.expires > Date.now()) return
      }
      sessionStorage.setItem(automaticRequestKey, JSON.stringify({ context, expires: Date.now() + 600_000 }))
      queueMicrotask(() => void resend(true))
    } catch {
      queueMicrotask(() => {
        setResendError(true)
        setResendMessage('Unable to request a verification email. Please try again later.')
      })
    }
  }, [invitation, managedVerification, resend, signup, user?.sub])

  const restartSignup = async () => {
    setRestarting(true)
    setRestartError(false)
    try {
      clearInvitation()
      await logout({ logoutParams: { returnTo: `${window.location.origin}?signup=restart` } })
      queryClient.clear()
    } catch {
      setRestartError(true)
      setRestarting(false)
    }
  }

  const inlineResend = signup || invitation
  const resendButton = <Button type="button" disabled={resending || secondsRemaining > 0} onClick={() => void resend()} sx={inlineResend ? { p: 0, minWidth: 0, verticalAlign: 'baseline' } : undefined}>
    {resending ? 'Requesting…' : inlineResend ? 'Resend verification email' : 'Request another email'}
  </Button>
  const resendGuidance = managedVerification
    ? <>Didn’t get the email? Check your spam folder or {resendButton}.</>
    : capability.isFetching
      ? <>Checking whether verification resend is available. Check your spam folder in the meantime.</>
      : capability.isError && !isSessionError(capability.error)
        ? <>Unable to check whether verification resend is available. <Button type="button" onClick={() => void capability.refetch()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>Try again</Button> or contact support.</>
        : capability.isError
          ? <>Check your spam folder while you sign in again.</>
        : <>Didn’t get the email? Check your spam folder. If it is missing or expired, contact support for help verifying your email.</>

  return (
    <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
      {signup ? <>
        <Typography>
          {email ? <>Check <strong>{email}</strong> for a verification link.</> : 'Check your inbox for a verification link.'}
          {' '}Open it to continue setting up your account.
        </Typography>
        <Typography>{resendGuidance}</Typography>
        <Typography>
          Wrong email address?{' '}
          <Button type="button" disabled={restarting} onClick={() => void restartSignup()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>
            {restarting ? 'Signing out…' : 'Sign up with a different email'}
          </Button>.
        </Typography>
      </> : invitation ? <>
        <Typography>
          {email ? <>Check <strong>{email}</strong> for a verification link.</> : 'Check your inbox for a verification link.'}
          {managedVerification ? ' Open it to continue.' : ' After verifying, return to this tab and select “I’ve verified my email” to continue.'}
        </Typography>
        <Typography>{resendGuidance}</Typography>
        <Typography>
          This invitation is for the email address above. To use a different address, request a new invitation.{' '}
          <Button type="button" disabled={restarting} onClick={() => void restartSignup()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>
            {restarting ? 'Signing out…' : 'Sign up with a different email'}
          </Button>.
        </Typography>
      </> : <>
        <Typography>Before {action}, verify the email address you used to sign in. Open the verification email, then return to this tab and continue.</Typography>
        <Typography variant="body2" color="text.secondary">{resendGuidance}</Typography>
      </>}
      {resendMessage && <Alert severity={resendError ? 'warning' : 'info'}>
        {retryAt && secondsRemaining === 0 ? 'You can request another verification email.' : resendMessage}
      </Alert>}
      {secondsRemaining > 0 && <Typography role="status" variant="body2">Try again in {Math.floor(secondsRemaining / 60)}:{String(secondsRemaining % 60).padStart(2, '0')}.</Typography>}
      {capability.isError && isSessionError(capability.error) && <ErrorAlert error={capability.error} loginHint={email} />}
      {sessionError !== null && <ErrorAlert error={sessionError} loginHint={email} />}
      {restartError && <Alert severity="error">Unable to sign out. Please try again.</Alert>}
    </Stack>
  )
}
