import { Alert, Button, CircularProgress, List, ListItemButton, ListItemText, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { allPages, ApiError, type ApiRequest, type Organization } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'

export function Organizations({ api, subject }: { api: ApiRequest; subject: string }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => api<{ id: string }>('/me'),
  })
  const unregistered = profile.error instanceof ApiError && profile.error.status === 404 &&
    profile.error.problemType === 'urn:identity:errors:user-inaccessible'
  const organizations = useQuery({
    queryKey: ['organizations', subject],
    queryFn: () => allPages<Organization>(api, '/me/organizations'),
    enabled: profile.isSuccess,
  })
  const create = useMutation({
    mutationFn: async () => {
      const organizationName = name.trim()
      const pending = pendingRequest(`organization.${subject}`, JSON.stringify([unregistered, organizationName]), () => ({ organizationName }))
      const result = await api<{ organizationId: string }>(unregistered ? '/onboarding/organizations' : '/organizations', {
        method: 'POST', body: pending.body, idempotencyKey: pending.key,
      })
      sessionStorage.removeItem(pending.storageKey)
      return result
    },
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`)
    },
  })

  if (profile.isLoading) return <CircularProgress aria-label="Loading organizations" />
  if (profile.error && !unregistered) return <ErrorAlert error={profile.error} />

  const submit = (event: FormEvent) => {
    event.preventDefault()
    create.mutate()
  }
  return (
    <Stack spacing={3}>
      <Typography variant="h4">Organizations</Typography>
      {unregistered && <Alert severity="info">Create your first organization to finish setting up your account. Your Auth0 email must be verified.</Alert>}
      {organizations.isLoading && profile.isSuccess && <CircularProgress aria-label="Loading organizations" />}
      {organizations.error && <ErrorAlert error={organizations.error} />}
      {organizations.data && (organizations.data.length ? (
        <List aria-label="Your organizations">
          {organizations.data.map((organization) => (
            <ListItemButton key={organization.id} component={Link} to={`/organizations/${organization.id}`}>
              <ListItemText primary={organization.name} secondary={organization.role} />
            </ListItemButton>
          ))}
        </List>
      ) : <Typography>You don't have any available organizations.</Typography>)}
      <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
        <Typography variant="h6">{unregistered ? 'Create your organization' : 'Create another organization'}</Typography>
        <TextField label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} />
        {create.error && <ErrorAlert error={create.error} />}
        <Button type="submit" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
      </Stack>
    </Stack>
  )
}
