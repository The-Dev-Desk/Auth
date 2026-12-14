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
              Return to the app tab where you started and select <strong>I&apos;ve verified my email</strong>.
              The app will confirm your verification status.
            </Typography>
            <Typography color="text.secondary">
              If the check cannot complete, select <strong>Sign in again</strong> in your original app tab.
              {success === 'false' && ' Contact your administrator if you still need help.'}
            </Typography>
          </Stack>
        </Box>
      </Container>
    </Box>
  )
}
