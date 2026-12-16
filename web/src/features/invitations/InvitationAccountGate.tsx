import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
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
  const started = useRef(false)
  const invitedEmail = preparation.data?.email ?? undefined
  const mismatch = Boolean(email && invitedEmail && email.toUpperCase() !== invitedEmail.toUpperCase())

  useEffect(() => {
    onTransitionChange?.(preparation.isPending || (mismatch && !switchError))
    return () => onTransitionChange?.(false)
  }, [mismatch, onTransitionChange, preparation.isPending, switchError])

  useEffect(() => {
    if (!mismatch || started.current) return
    started.current = true
    void (async () => {
      try {
        await switchInvitationAccount(() => logout({ logoutParams: { returnTo: window.location.origin } }))
      } catch {
        setSwitchError(true)
      }
    })()
  }, [logout, mismatch])

  if (preparation.isPending || (mismatch && !switchError))
    return <TransitionLoading label="Preparing your invitation" />
  if (mismatch) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Alert severity="error">Unable to switch accounts safely. Please sign out and reopen your invitation.</Alert>
      <Button onClick={() => window.location.reload()}>Try again</Button>
    </Stack>
  )
  if (preparation.error instanceof Error && preparation.error.message === 'invitation-unavailable')
    return <Alert severity="error">This invitation is unavailable. Ask the organization for a new invitation.</Alert>
  return <AcceptInvitation api={api} subject={subject} email={email} invitedEmail={invitedEmail} emailVerified={emailVerified} onTransitionChange={onTransitionChange} />
}
