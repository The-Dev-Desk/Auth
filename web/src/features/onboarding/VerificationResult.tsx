import { Alert, Box, Container, Stack, Typography } from '@mui/material'
import { brand } from '../../brand'

export function VerificationResult({ search }: { search: string }) {
  const values = new URLSearchParams(search).getAll('success')
  const success = values.length === 1 ? values[0] : null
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
            <Typography>
              {success === 'false'
                ? 'Return to the app tab where you started to request another verification email.'
                : 'Return to the app tab where you started and continue. The app will confirm your verification status.'}
            </Typography>
            <Typography color="text.secondary">
              If your session has expired, sign in again in your original app tab.
              {success === 'false' && ' Contact your administrator if you still need help.'}
            </Typography>
          </Stack>
        </Box>
      </Container>
    </Box>
  )
}
