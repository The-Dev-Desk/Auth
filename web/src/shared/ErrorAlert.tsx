import { Alert, Button, Stack } from '@mui/material'
import { useAuth0 } from '@auth0/auth0-react'
import { ApiError } from './api'

export function ErrorAlert({ error }: { error: unknown }) {
  const { loginWithRedirect } = useAuth0()
  const mfa = error instanceof ApiError && error.problemType?.endsWith(':mfa-required')
  const verified = error instanceof ApiError && error.problemType?.endsWith(':identity-not-verified')
  return (
    <Alert severity="error">
      <Stack spacing={1}>
        <span>{verified ? 'Please verify your email with Auth0, then try again.' : error instanceof Error ? error.message : 'Something went wrong.'}</span>
        {mfa && <Button onClick={() => void loginWithRedirect({
          appState: { returnTo: window.location.pathname },
          authorizationParams: { prompt: 'login' },
        })}>Sign in again with MFA</Button>}
      </Stack>
    </Alert>
  )
}
