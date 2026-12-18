import { Alert, Button, Stack, Typography } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { useEffect } from 'react'
import { Link } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { AccountDeletion } from './AccountDeletion'
import { getAccountProfile } from './accountProfile'
import { DisplayNameSettings } from './DisplayNameSettings'

export function AccountSettings({ api, subject, email, signOut, onVerificationWaitChange }: {
  api: ApiRequest; subject: string; email?: string; signOut: () => Promise<void>
  onVerificationWaitChange?: (waiting: boolean) => void
}) {
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => getAccountProfile(api, true),
    retry: false,
  })
  const waitingForVerification = isEmailNotVerified(profile.error)
  useEffect(() => {
    onVerificationWaitChange?.(waitingForVerification)
    return () => onVerificationWaitChange?.(false)
  }, [onVerificationWaitChange, waitingForVerification])

  if (profile.isLoading) return <TransitionLoading label="Getting things ready" />
  if (waitingForVerification) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Verify your email</Typography>
      <VerificationHelp action="creating your account" signup email={email} />
      <Button onClick={() => void profile.refetch()}>Check again</Button>
    </Stack>
  )
  if (profile.error instanceof ApiError && profile.error.problemType === 'urn:identity:errors:organization-attempt-pending') return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Alert severity="info">You have an unfinished organization setup. Continue or cancel it before creating your account.</Alert>
      <Button component={Link} to="/create-organization" variant="contained">Continue setup</Button>
    </Stack>
  )
  if (profile.error) return <ErrorAlert error={profile.error} onRetry={() => void profile.refetch()} />
  return (
    <Stack spacing={2}>
      <Typography component="h1" variant="h4">Account settings</Typography>
      <DisplayNameSettings api={api} subject={subject} />
      <AccountDeletion api={api} subject={subject} signOut={signOut} />
    </Stack>
  )
}
