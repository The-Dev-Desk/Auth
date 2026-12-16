import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, Typography } from '@mui/material'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { clearInvitation, getInvitation } from './invitationToken'
import { switchInvitationAccount } from './switchInvitationAccount'

export function AcceptInvitation({ api, subject, email, invitedEmail, emailVerified, onTransitionChange }: {
  api: ApiRequest; subject: string; email?: string; invitedEmail?: string; emailVerified?: boolean; onTransitionChange?: (loading: boolean) => void
}) {
  const { logout } = useAuth0()
  const [signInError, setSignInError] = useState(false)
  const [switchingAccount, setSwitchingAccount] = useState(false)
  const location = useLocation()
  const [verificationContinued, setVerificationContinued] = useState(
    () => new URLSearchParams(location.search).get('verification') === 'complete',
  )
  const token = getInvitation()
  const started = useRef(false)
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  useEffect(() => {
    onTransitionChange?.(switchingAccount)
    return () => onTransitionChange?.(false)
  }, [onTransitionChange, switchingAccount])
  const accept = useMutation({
    mutationKey: ['invitation-accept', subject],
    mutationFn: () => api<{ organizationId: string }>('/invitations/accept', { method: 'POST', body: { token } }),
    onSuccess: async () => {
      clearInvitation()
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate('/', { replace: true })
    },
    onError: (error) => {
      if (isEmailNotVerified(error)) setVerificationContinued(false)
    },
  })
  const { mutate } = accept
  useEffect(() => {
    if (!token || started.current || (emailVerified !== true && !verificationContinued)) return
    started.current = true
    mutate()
  }, [emailVerified, mutate, token, verificationContinued])
  const switchAccount = async () => {
    setSignInError(false)
    setSwitchingAccount(true)
    try {
      await switchInvitationAccount(() => logout({ logoutParams: { returnTo: window.location.origin } }))
    } catch {
      setSignInError(true)
    } finally {
      setSwitchingAccount(false)
    }
  }

  if (accept.isPending || (accept.isIdle && token && (emailVerified === true || verificationContinued)))
    return <TransitionLoading label="Accepting your invitation" />
  if (switchingAccount) return <TransitionLoading label="Switching accounts" />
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
      ) : <ErrorAlert error={accept.error} loginHint={invitedEmail} />)}
      {signInError && <Alert severity="error">Unable to switch accounts. Please try again.</Alert>}
      {waitingForVerification
        ? <Button onClick={() => { accept.reset(); started.current = true; setVerificationContinued(true); accept.mutate() }}>I’ve verified my email</Button>
        : <Button variant="contained" onClick={() => { accept.reset(); accept.mutate() }}>Try again</Button>}
      <Button disabled={accept.isPending} onClick={() => void switchAccount()}>Sign in with another account</Button>
    </Stack>
  )
}
