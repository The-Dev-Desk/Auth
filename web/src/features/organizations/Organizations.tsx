import { Button, Chip, CircularProgress, List, ListItemButton, ListItemText, Paper, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { allPages, ApiError, isEmailNotVerified, type ApiRequest, type Organization } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { VerificationHelp } from '../onboarding/VerificationHelp'

export function Organizations({ api, subject, emailVerified }: { api: ApiRequest; subject: string; emailVerified: boolean | undefined }) {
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
    <Stack spacing={4}>
      <Stack spacing={1}>
        <Typography component="h1" variant="h4">{unregistered ? 'Set up your organization' : 'Organizations'}</Typography>
        <Typography color="text.secondary">{unregistered ? 'Choose a name to get started. You can invite people after setup.' : 'Choose an organization to view its members and invite people.'}</Typography>
      </Stack>
      {organizations.isLoading && profile.isSuccess && <CircularProgress aria-label="Loading organizations" />}
      {organizations.error && <ErrorAlert error={organizations.error} />}
      {organizations.data && (organizations.data.length ? (
        <List aria-label="Your organizations" disablePadding sx={{ display: 'grid', gap: 1 }}>
          {organizations.data.map((organization) => (
            <ListItemButton key={organization.id} component={Link} to={`/organizations/${organization.id}`} sx={{ border: 1, borderColor: 'divider', borderRadius: 2, gap: 2 }}>
              <ListItemText primary={organization.name} />
              <Chip label={organization.role} size="small" variant="outlined" />
            </ListItemButton>
          ))}
        </List>
      ) : <Typography>You don't have any available organizations.</Typography>)}
      <Paper component="section" aria-labelledby="create-organization-heading" variant="outlined" sx={{ p: { xs: 2, sm: 3 }, bgcolor: 'background.default' }}>
        <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
          <Typography id="create-organization-heading" component="h2" variant="h6">{unregistered ? 'Create your organization' : 'Create another organization'}</Typography>
          {unregistered && (emailVerified !== true || isEmailNotVerified(create.error)) && <VerificationHelp action="creating your organization" />}
          <TextField label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} sx={{ width: '100%', maxWidth: 400 }} />
          {create.error && <ErrorAlert error={create.error} />}
          <Button type="submit" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
        </Stack>
      </Paper>
    </Stack>
  )
}
