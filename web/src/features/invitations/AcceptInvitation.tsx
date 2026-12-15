import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { clearInvitation, getInvitation } from './invitationToken'

export function AcceptInvitation({ api, subject, email, emailVerified }: { api: ApiRequest; subject: string; email?: string; emailVerified?: boolean }) {
  const { loginWithRedirect } = useAuth0()
  const [signInError, setSignInError] = useState(false)
  const token = getInvitation()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const accept = useMutation({
    mutationFn: () => api<{ organizationId: string }>('/invitations/accept', { method: 'POST', body: { token } }),
    onSuccess: async (result) => {
      clearInvitation()
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`, { replace: true })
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
  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography variant="h4">Accept invitation</Typography>
      <Typography>Sign in with the verified email address that received this invitation.</Typography>
      {email && <Typography color="text.secondary">Signed in as <strong>{email}</strong>.</Typography>}
      {(emailVerified !== true || isEmailNotVerified(accept.error)) && <VerificationHelp action="accepting this invitation" />}
      {accept.error && (accept.error instanceof ApiError && accept.error.status === 404 ? (
        <Alert severity="error">This invitation could not be accepted. Check that you signed in with the email that received it, or ask the organization for help or a new invitation.</Alert>
      ) : <ErrorAlert error={accept.error} />)}
      {signInError && <Alert severity="error">Unable to start sign-in. Please try again.</Alert>}
      <Button variant="contained" disabled={accept.isPending} onClick={() => accept.mutate()}>{accept.isPending ? 'Accepting…' : 'Accept invitation'}</Button>
      <Button disabled={accept.isPending} onClick={() => void switchAccount()}>Sign in with another account</Button>
    </Stack>
  )
}
