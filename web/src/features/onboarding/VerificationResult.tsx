import { Alert, Box, Container, Link, Stack, Typography } from '@mui/material'
import { useEffect } from 'react'
import { brand } from '../../brand'

const redirectToSignIn = () => window.location.replace('/?verification=complete')

export function VerificationResult({ search, redirect = redirectToSignIn }: {
  search: string
  redirect?: () => void
}) {
  const values = new URLSearchParams(search).getAll('success')
  const success = values.length === 1 ? values[0] : null
  useEffect(() => {
    if (success === 'true') redirect()
  }, [success, redirect])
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
            {success === 'true' ? (
              <Typography>Taking you to sign in. If you are not redirected, <Link href="/?verification=complete">continue to sign in</Link>.</Typography>
            ) : (
              <>
                <Typography>Return to the app tab where you started to request another verification email or sign in again.</Typography>
                <Typography color="text.secondary">Contact your administrator if you still need help.</Typography>
              </>
            )}
          </Stack>
        </Box>
      </Container>
    </Box>
  )
}
