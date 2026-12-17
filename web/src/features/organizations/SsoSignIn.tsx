import { useAuth0 } from '@auth0/auth0-react'
import { Alert, Button, Stack, TextField, Typography } from '@mui/material'
import { useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router-dom'

const organizationPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const connectionPattern = /^[a-zA-Z0-9]+(?:-[a-zA-Z0-9]+)*$/

export function SsoSignIn() {
  const { loginWithRedirect } = useAuth0()
  const location = useLocation()
  const [organizationId, setOrganizationId] = useState(() => new URLSearchParams(location.search).get('organization') ?? '')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const id = organizationId.trim()
    if (!organizationPattern.test(id)) {
      setError('Enter the organization ID supplied by your administrator.')
      return
    }
    setPending(true)
    setError(null)
    const controller = new AbortController()
    const timeout = window.setTimeout(() => controller.abort(), 10_000)
    try {
      const response = await fetch(`/v1/sso/${encodeURIComponent(id)}`, {
        signal: controller.signal, cache: 'no-store', credentials: 'omit', redirect: 'error',
      })
      if (response.status === 404) throw new Error('sso-unavailable')
      if (!response.ok) throw new Error('sso-error')
      const data: unknown = await response.json()
      if (!data || typeof data !== 'object' || !('connection' in data) ||
          typeof data.connection !== 'string' || data.connection.length > 128 || !connectionPattern.test(data.connection))
        throw new Error('sso-error')
      await loginWithRedirect({ appState: { returnTo: '/' }, authorizationParams: { connection: data.connection, prompt: 'login' } })
    } catch (reason) {
      setError(reason instanceof Error && reason.message === 'sso-unavailable'
        ? 'SSO is unavailable for this organization.' : 'Unable to start SSO right now. Please try again.')
    } finally {
      window.clearTimeout(timeout)
      setPending(false)
    }
  }

  return (
    <Stack component="form" onSubmit={(event) => void submit(event)} spacing={2} sx={{ alignItems: 'flex-start', maxWidth: 480 }}>
      <Typography component="h1" variant="h4">Sign in with SSO</Typography>
      <Typography>Enter the organization ID supplied by your administrator.</Typography>
      <TextField label="Organization ID" required fullWidth value={organizationId}
        onChange={(event) => setOrganizationId(event.target.value)} slotProps={{ htmlInput: { maxLength: 36 } }} />
      {error && <Alert severity="error">{error}</Alert>}
      <Button type="submit" variant="contained" disabled={pending}>{pending ? 'Opening sign-in…' : 'Continue with SSO'}</Button>
      <Button component={Link} to="/">Back to sign in</Button>
    </Stack>
  )
}
