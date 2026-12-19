import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, isSessionError, retryTime } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { clearInvitation, getInvitation } from '../invitations/invitationToken'

const automaticRequestKey = 'identity.verification-email-request'

function getRecentAutomaticRequest(context: string) {
  const previous = sessionStorage.getItem(automaticRequestKey)
  const saved: unknown = previous ? JSON.parse(previous) : null
  if (!saved || typeof saved !== 'object' || !('context' in saved) || saved.context !== context ||
      !('expires' in saved) || typeof saved.expires !== 'number' || saved.expires <= Date.now()) return null
  return { expires: saved.expires, accepted: 'accepted' in saved && saved.accepted === true }
}

export function VerificationHelp({ action, signup = false, invitation = false, email }: {
  action: string; signup?: boolean; invitation?: boolean; email?: string
}) {
  const { getAccessTokenSilently, logout, user } = useAuth0()
  const subject = user?.sub
  const managedConfigured = import.meta.env.VITE_MANAGED_VERIFICATION_ENABLED === 'true'
  const capability = useQuery({
    queryKey: ['managed-verification-capability', subject],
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
  const [automaticPhase, setAutomaticPhase] = useState<'checking' | 'requesting' | 'idle'>(
    () => managedConfigured && (signup || invitation) && subject ? 'checking' : 'idle',
  )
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
      if (subject && (signup || invitation)) {
        const context = JSON.stringify([subject, invitation ? getInvitation() : null])
        const saved = getRecentAutomaticRequest(context)
        if (saved?.accepted) {
          sessionStorage.setItem(automaticRequestKey, JSON.stringify({ context, expires: saved.expires }))
        }
      }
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
        setResendMessage('Your verification email has been requested. It may take some time to arrive.')
        if (subject && (signup || invitation)) {
          try {
            const context = JSON.stringify([subject, invitation ? getInvitation() : null])
            const saved = getRecentAutomaticRequest(context)
            sessionStorage.setItem(automaticRequestKey, JSON.stringify({
              context, expires: saved?.expires ?? Date.now() + 600_000, accepted: true,
            }))
          } catch {
            setResendError(true)
            setResendMessage('Your verification email was requested, but this browser could not save the confirmation.')
          }
        }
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
      if (automatic) setAutomaticPhase('idle')
    }
  }, [getAccessTokenSilently, invitation, managedVerification, signup, subject])

  useEffect(() => {
    if (!capability.isFetching && !managedVerification) {
      queueMicrotask(() => setAutomaticPhase('idle'))
      return
    }
    if (!managedVerification || (!signup && !invitation) || !subject || automaticStarted.current) return
    automaticStarted.current = true
    try {
      const context = JSON.stringify([subject, invitation ? getInvitation() : null])
      const saved = getRecentAutomaticRequest(context)
      if (saved) {
        queueMicrotask(() => {
          if (saved.accepted) {
            setResendError(false)
            setResendMessage('Your verification email has been requested. It may take some time to arrive.')
          }
          setAutomaticPhase('idle')
        })
        return
      }
      sessionStorage.setItem(automaticRequestKey, JSON.stringify({ context, expires: Date.now() + 600_000 }))
      queueMicrotask(() => {
        setAutomaticPhase('requesting')
        void resend(true)
      })
    } catch {
      queueMicrotask(() => {
        setAutomaticPhase('idle')
        setResendError(true)
        setResendMessage('Unable to request a verification email. Please try again later.')
      })
    }
  }, [capability.isFetching, invitation, managedVerification, resend, signup, subject])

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
      ? automaticPhase === 'checking'
        ? <>Check your spam folder if the email doesn’t arrive.</>
        : <>Checking whether verification resend is available. Check your spam folder in the meantime.</>
      : capability.isError && !isSessionError(capability.error)
        ? <>Unable to check whether verification resend is available. <Button type="button" onClick={() => void capability.refetch()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>Try again</Button> or contact support.</>
        : capability.isError
          ? <>Check your spam folder while you sign in again.</>
        : <>Didn’t get the email? Check your spam folder. If it is missing or expired, contact support for help verifying your email.</>

  const resendHelp = <Typography variant={inlineResend ? 'body1' : 'body2'} color={inlineResend ? undefined : 'text.secondary'}>{resendGuidance}</Typography>

  return (
    <Stack spacing={3} sx={{ alignItems: 'flex-start' }}>
      {signup ? <>
        <Typography>
          {email ? <>Open the verification link for <strong>{email}</strong> to continue setting up your account.</>
            : 'Open the verification link in your email to continue setting up your account.'}
        </Typography>
        <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
          {resendHelp}
          <Typography>
            Wrong email address?{' '}
            <Button type="button" disabled={restarting} onClick={() => void restartSignup()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>
              {restarting ? 'Signing out…' : 'Sign up with a different email'}
            </Button>.
          </Typography>
        </Stack>
      </> : invitation ? <>
        <Typography>
          {email ? <>Check <strong>{email}</strong> for a verification link.</> : 'Check your inbox for a verification link.'}
          {managedVerification ? ' Open it to continue.' : ' After verifying, return to this tab and select “I’ve verified my email” to continue.'}
        </Typography>
        <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
          {resendHelp}
          <Typography>
            This invitation is for the email address above. To use a different address, request a new invitation.{' '}
            <Button type="button" disabled={restarting} onClick={() => void restartSignup()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>
              {restarting ? 'Signing out…' : 'Sign up with a different email'}
            </Button>.
          </Typography>
        </Stack>
      </> : <>
        <Typography>Before {action}, verify the email address you used to sign in. Open the verification email, then return to this tab and continue.</Typography>
        {resendHelp}
      </>}
      {(automaticPhase !== 'idle' || resending || resendMessage) && <Alert severity={resendMessage && resendError ? 'warning' : 'info'} role={resendMessage && resendError ? 'alert' : 'status'}>
        {automaticPhase === 'checking' ? 'Checking whether verification email is available…'
          : automaticPhase === 'requesting' || resending ? 'Requesting your verification email…'
            : retryAt && secondsRemaining === 0 ? 'You can request another verification email.' : resendMessage}
      </Alert>}
      {secondsRemaining > 0 && <Typography role="status" variant="body2">Try again in {Math.floor(secondsRemaining / 60)}:{String(secondsRemaining % 60).padStart(2, '0')}.</Typography>}
      {capability.isError && isSessionError(capability.error) && <ErrorAlert error={capability.error} loginHint={email} />}
      {sessionError !== null && <ErrorAlert error={sessionError} loginHint={email} />}
      {restartError && <Alert severity="error">Unable to sign out. Please try again.</Alert>}
    </Stack>
  )
}
