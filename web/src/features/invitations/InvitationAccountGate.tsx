import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack } from '@mui/material'
import { useEffect, useState } from 'react'
import type { ApiRequest } from '../../shared/api'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { AcceptInvitation } from './AcceptInvitation'
import { switchInvitationAccount } from './switchInvitationAccount'
import { useInvitationPreparation } from './useInvitationPreparation'

export function InvitationAccountGate({ api, subject, email, emailVerified, onTransitionChange }: {
  api: ApiRequest; subject: string; email?: string; emailVerified?: boolean; onTransitionChange?: (loading: boolean) => void
}) {
  const { logout } = useAuth0()
  const preparation = useInvitationPreparation()
  const [switchError, setSwitchError] = useState(false)
  const [switching, setSwitching] = useState(false)
  const invitedEmail = preparation.data?.email ?? undefined
  const mismatch = Boolean(email && invitedEmail && email.toUpperCase() !== invitedEmail.toUpperCase())

  useEffect(() => {
    onTransitionChange?.(preparation.isPending || switching)
    return () => onTransitionChange?.(false)
  }, [onTransitionChange, preparation.isPending, switching])

  const switchAccount = async () => {
    setSwitchError(false)
    setSwitching(true)
    try {
      await switchInvitationAccount(() => logout({ logoutParams: { returnTo: window.location.origin } }))
    } catch {
      setSwitchError(true)
      setSwitching(false)
    }
  }

  if (preparation.isPending || switching)
    return <TransitionLoading label="Preparing your invitation" />
  if (mismatch) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Alert severity="warning">This invitation is for {invitedEmail}, but you are signed in as {email}.</Alert>
      {switchError && <Alert severity="error">Unable to switch accounts safely. Please try again.</Alert>}
      <Button onClick={() => void switchAccount()}>Sign in with another account</Button>
    </Stack>
  )
  if (preparation.error instanceof Error && preparation.error.message === 'invitation-unavailable')
    return <Alert severity="error">This invitation is unavailable. Ask the organization for a new invitation.</Alert>
  if (preparation.error) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Alert severity="error">Unable to check this invitation. Try again before accepting it.</Alert>
      <Button onClick={() => void preparation.refetch()}>Try again</Button>
    </Stack>
  )
  if (preparation.data?.accountStatus !== 'accepted' && !preparation.data?.organizationName) return (
    <Alert severity="error">Unable to identify the inviting organization. Contact the organization for help.</Alert>
  )
  return <AcceptInvitation api={api} subject={subject} email={email} invitedEmail={invitedEmail}
    organizationName={preparation.data && 'organizationName' in preparation.data ? preparation.data.organizationName : undefined}
    emailVerified={emailVerified} onTransitionChange={onTransitionChange} />
}
