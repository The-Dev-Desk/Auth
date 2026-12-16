import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { clearInvitation, getInvitation, openInvitationVerificationChannel } from './invitationToken'

export function AcceptInvitation({ api, subject, email, emailVerified }: { api: ApiRequest; subject: string; email?: string; emailVerified?: boolean }) {
  const { loginWithRedirect } = useAuth0()
  const [signInError, setSignInError] = useState(false)
  const location = useLocation()
  const [verificationContinued, setVerificationContinued] = useState(
    () => new URLSearchParams(location.search).get('verification') === 'complete',
  )
  const token = getInvitation()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  useEffect(() => {
    if (!token) return
    const channel = openInvitationVerificationChannel()
    if (!channel) return
    channel.onmessage = (event: MessageEvent<unknown>) => {
      if (event.data === 'verification-complete') {
        setVerificationContinued(true)
        channel.postMessage('invitation-pending')
      }
    }
    return () => channel.close()
  }, [token])
  const accept = useMutation({
    mutationKey: ['invitation-accept', subject],
    mutationFn: () => api<{ organizationId: string }>('/invitations/accept', { method: 'POST', body: { token } }),
    onSuccess: async (result) => {
      clearInvitation()
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`, { replace: true })
    },
    onError: (error) => {
      if (isEmailNotVerified(error)) setVerificationContinued(false)
    },
  })
  const switchAccount = async () => {
    setSignInError(false)
    try {
      await loginWithRedirect({
        appState: { returnTo: '/invitations/accept' },
        authorizationParams: { prompt: 'login' },
      })
    } catch {
      setSignInError(true)
    }
  }

  if (!token) return <Alert severity="error">No invitation was found. Open your invitation link again. <Link to="/">Home</Link></Alert>
  const waitingForVerification = (emailVerified !== true && !verificationContinued) || isEmailNotVerified(accept.error)
  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">{waitingForVerification ? 'Verify your email' : 'Accept invitation'}</Typography>
      {waitingForVerification
        ? <VerificationHelp action="accepting this invitation" invitation email={email} />
        : <>
          <Typography>Use the email address that received this invitation.</Typography>
          {email && <Typography color="text.secondary">Signed in as <strong>{email}</strong>.</Typography>}
        </>}
      {accept.error && (accept.error instanceof ApiError && accept.error.status === 404 ? (
        <Alert severity="error">This invitation could not be accepted. Check that you signed in with the email that received it, or ask the organization for help or a new invitation.</Alert>
      ) : <ErrorAlert error={accept.error} />)}
      {signInError && <Alert severity="error">Unable to start sign-in. Please try again.</Alert>}
      {waitingForVerification
        ? <Button onClick={() => { accept.reset(); setVerificationContinued(true) }}>I’ve verified my email</Button>
        : <Button variant="contained" disabled={accept.isPending} onClick={() => accept.mutate()}>{accept.isPending ? 'Accepting…' : 'Accept invitation'}</Button>}
      <Button disabled={accept.isPending} onClick={() => void switchAccount()}>Sign in with another account</Button>
    </Stack>
  )
}
