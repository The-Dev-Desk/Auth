import { Alert, Box, Container, Link, Stack, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { brand } from '../../brand'
import { getInvitation, openInvitationVerificationChannel } from '../invitations/invitationToken'
import { LoadingState } from '../../shared/LoadingState'

const redirectToApp = (path: string) => window.location.replace(path)

export function VerificationResult({ search, redirect = redirectToApp }: {
  search: string
  redirect?: (path: string) => void
}) {
  const values = new URLSearchParams(search).getAll('success')
  const success = values.length === 1 ? values[0] : null
  const hasInvitation = Boolean(getInvitation())
  const [invitationWaiting, setInvitationWaiting] = useState(false)
  const returnTo = hasInvitation ? '/invitations/accept?verification=complete' : '/?verification=complete'
  useEffect(() => {
    if (success !== 'true') return
    if (hasInvitation) {
      redirect(returnTo)
      return
    }
    const channel = openInvitationVerificationChannel()
    if (!channel) {
      redirect(returnTo)
      return
    }
    let foundInvitation = false
    channel.onmessage = (event: MessageEvent<unknown>) => {
      if (event.data === 'invitation-pending') {
        foundInvitation = true
        setInvitationWaiting(true)
      }
    }
    channel.postMessage('verification-complete')
    const timer = window.setTimeout(() => {
      channel.close()
      if (!foundInvitation) redirect(returnTo)
    }, 500)
    return () => { window.clearTimeout(timer); channel.close() }
  }, [success, redirect, returnTo, hasInvitation])
  const title = success === 'true'
    ? 'Email verification complete'
    : success === 'false'
      ? 'Email verification was not completed'
      : 'Verification status unavailable'

  return (
    <Box sx={{ minHeight: '100vh', bgcolor: 'background.default', py: { xs: 6, sm: 9 } }}>
      <Container maxWidth="sm">
        <Box component="main" sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: { xs: 3, sm: 5 } }}>
          <Stack spacing={3} sx={{ alignItems: 'flex-start' }}>
            <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
              <Box component="img" src={brand.markUrl} alt="" sx={{ width: 36, height: 36 }} />
              <Typography variant="h6">{brand.name}</Typography>
            </Stack>
            <Typography component="h1" variant="h4">{title}</Typography>
            {success === 'false' && (
              <Alert severity="error">The verification link may have expired or already been used.</Alert>
            )}
            {success === 'true' ? invitationWaiting ? (
              <>
                <Typography>Return to your invitation tab to accept your invitation. If you closed it, open the invitation email again.</Typography>
                <Typography variant="body2">Not accepting an invitation? <Link href="/?verification=complete">Continue to sign in</Link>.</Typography>
              </>
            ) : (
              <>
                <LoadingState label="Returning to the app" />
                <Typography>If you are not redirected, <Link href={returnTo}>continue</Link>.</Typography>
              </>
            ) : (
              <>
                <Typography>Check your account or request another verification email.</Typography>
                <Link href={hasInvitation ? '/invitations/accept' : '/'}>Continue to the app</Link>
              </>
            )}
          </Stack>
        </Box>
      </Container>
    </Box>
  )
}
