import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError, isSessionError } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { clearInvitation } from '../invitations/invitationToken'

export function VerificationHelp({ action, signup = false, invitation = false, email }: {
  action: string; signup?: boolean; invitation?: boolean; email?: string
}) {
  const { getAccessTokenSilently, logout } = useAuth0()
  const queryClient = useQueryClient()
  const [resending, setResending] = useState(false)
  const [restarting, setRestarting] = useState(false)
  const [restartError, setRestartError] = useState(false)
  const [resendMessage, setResendMessage] = useState('')
  const [resendError, setResendError] = useState(false)
  const [sessionError, setSessionError] = useState<unknown>(null)

  const resend = async () => {
    setResending(true)
    setResendMessage('')
    setSessionError(null)
    try {
      const token = await getAccessTokenSilently({ timeoutInSeconds: 10 })
      if (!token) throw new ApiError(401, undefined, 'Missing access token')
      const response = await fetch('/v1/me/verification-email', {
        method: 'POST',
        headers: { Authorization: `Bearer ${token}` },
        cache: 'no-store',
        credentials: 'omit',
        redirect: 'error',
      })
      if (response.status === 401) throw new ApiError(401, undefined, 'Session expired')
      if (response.status !== 202) {
        setResendError(true)
        setResendMessage(response.status === 429
          ? 'Please wait before requesting another verification email.'
          : response.status === 503
            ? 'Verification email requests are currently unavailable. Please try again later or contact support.'
            : 'Unable to request a verification email. Please try again later.')
      } else {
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
      setResending(false)
    }
  }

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
  const resendButton = <Button type="button" disabled={resending} onClick={() => void resend()} sx={inlineResend ? { p: 0, minWidth: 0, verticalAlign: 'baseline' } : undefined}>
    {resending ? 'Requesting…' : inlineResend ? 'Resend verification email' : 'Request another email'}
  </Button>

  return (
    <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
      {signup ? <>
        <Typography>
          {email ? <>Check <strong>{email}</strong> for a verification link.</> : 'Check your inbox for a verification link.'}
          {' '}Open it to continue setting up your account.
        </Typography>
        <Typography>Didn’t get the email? Check your spam folder or {resendButton}.</Typography>
        <Typography>
          Wrong email address?{' '}
          <Button type="button" disabled={restarting} onClick={() => void restartSignup()} sx={{ p: 0, minWidth: 0, verticalAlign: 'baseline' }}>
            {restarting ? 'Signing out…' : 'Sign up with a different email'}
          </Button>.
        </Typography>
      </> : invitation ? <>
        <Typography>
          {email ? <>Check <strong>{email}</strong> for a verification link.</> : 'Check your inbox for a verification link.'}
          {' '}After verifying, return to this tab to accept your invitation.
        </Typography>
        <Typography>Didn’t get the email? Check your spam folder or {resendButton}.</Typography>
      </> : <>
        <Typography>Before {action}, verify the email address you used to sign in. Open the verification email, then return to this tab and continue.</Typography>
        <Typography variant="body2" color="text.secondary">Check your spam folder if you do not see the email.</Typography>
        {resendButton}
      </>}
      {resendMessage && <Alert severity={resendError ? 'warning' : 'info'}>{resendMessage}</Alert>}
      {sessionError !== null && <ErrorAlert error={sessionError} />}
      {restartError && <Alert severity="error">Unable to sign out. Please try again.</Alert>}
    </Stack>
  )
}
