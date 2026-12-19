import { Alert, Box, Button, Container, Link, Stack, Typography } from '@mui/material'
import { useEffect } from 'react'
import { brand } from '../../brand'
import { getInvitation } from '../invitations/invitationToken'
import { TransitionLoading } from '../../shared/TransitionLoading'

const redirectToApp = (path: string) => window.location.replace(path)

export function VerificationResult({ search, redirect = redirectToApp }: {
  search: string
  redirect?: (path: string) => void
}) {
  const values = new URLSearchParams(search).getAll('success')
  const success = values.length === 1 ? values[0] : null
  const hasInvitation = Boolean(getInvitation())
  const returnTo = hasInvitation ? '/invitations/accept?verification=complete' : '/?verification=complete'
  useEffect(() => {
    if (success !== 'true') return
    redirect(returnTo)
  }, [success, redirect, returnTo, hasInvitation])
  const title = success === 'true'
    ? 'Email verification complete'
    : success === 'false'
      ? 'Email verification was not completed'
      : 'Verification status unavailable'

  if (success === 'true') return (
    <TransitionLoading label="Returning to the app">
      <Typography variant="body2">If you are not redirected, <Link href={returnTo}>continue</Link>.</Typography>
    </TransitionLoading>
  )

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
            <Typography>Continue to {brand.name} and sign in if prompted to request another verification email.</Typography>
            <Button variant="contained" href={hasInvitation ? '/invitations/accept' : '/'}>Continue to {brand.name}</Button>
          </Stack>
        </Box>
      </Container>
    </Box>
  )
}
