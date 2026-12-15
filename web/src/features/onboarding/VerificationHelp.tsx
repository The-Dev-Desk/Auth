import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ApiError, isSessionError } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'

export function VerificationHelp({ action, signup = false, email }: { action: string; signup?: boolean; email?: string }) {
  const { getAccessTokenSilently } = useAuth0()
  const [resending, setResending] = useState(false)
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

  return (
    <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
      <Typography>
        {signup
          ? email ? `Check ${email} for your verification link, then continue.` : 'Open the verification link in your email, then continue.'
          : `Before ${action}, verify the email address you used to sign in. Open the verification email, then return to this tab and continue.`}
      </Typography>
      <Typography variant="body2" color="text.secondary">Check your spam folder if you do not see the email.</Typography>
      {resendMessage && <Alert severity={resendError ? 'warning' : 'info'}>{resendMessage}</Alert>}
      {sessionError !== null && <ErrorAlert error={sessionError} />}
      {signup && <Button variant="contained" component={Link} to="/?verification=complete">Continue</Button>}
      <Button type="button" disabled={resending} onClick={() => void resend()}>{resending ? 'Requesting…' : 'Request another email'}</Button>
    </Stack>
  )
}
