import Add from '@mui/icons-material/Add'
import { Alert, Button, Chip, CircularProgress, Dialog, DialogContent, DialogTitle, List, ListItem, ListItemButton, ListItemText, Paper, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest, type Organization, type Page } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { formatOrganizationId } from './formatOrganizationId'
import { OrganizationId } from './OrganizationId'

type ArchivedOrganization = { id: string; name: string; version: number }

export function Organizations({ api, subject, emailVerified }: { api: ApiRequest; subject: string; emailVerified: boolean | undefined }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [searchInput, setSearchInput] = useState('')
  const [search, setSearch] = useState('')
  const [cursors, setCursors] = useState<(string | null)[]>([null])
  const cursor = cursors[cursors.length - 1]
  const [archivedCursors, setArchivedCursors] = useState<(string | null)[]>([null])
  const archivedCursor = archivedCursors[archivedCursors.length - 1]
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => api<{ id: string }>('/me'),
  })
  const unregistered = profile.error instanceof ApiError && profile.error.status === 404 &&
    profile.error.problemType === 'urn:identity:errors:user-inaccessible'
  const organizations = useQuery({
    queryKey: ['organizations', subject, 'list', search, cursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'name', search })
      if (cursor) params.set('cursor', cursor)
      return api<Page<Organization>>(`/me/organizations?${params}`)
    },
    enabled: profile.isSuccess,
  })
  const archived = useQuery({
    queryKey: ['archived-organizations', subject, archivedCursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25' })
      if (archivedCursor) params.set('cursor', archivedCursor)
      return api<Page<ArchivedOrganization>>(`/me/archived-organizations?${params}`)
    },
    enabled: profile.isSuccess,
  })
  const deletionCapability = useQuery({
    queryKey: ['organization-deletion-capability', subject],
    queryFn: async () => {
      const result = await api<{ organizationDeletion?: unknown }>('/capabilities')
      if (typeof result.organizationDeletion !== 'boolean') throw new Error('Invalid capabilities response')
      return result.organizationDeletion
    },
    enabled: (archived.data?.items.length ?? 0) > 0,
    retry: false,
  })
  const restore = useMutation({
    mutationFn: (organization: ArchivedOrganization) => api(`/organizations/${organization.id}/restore`, {
      method: 'POST', expectedVersion: organization.version,
    }),
    onSuccess: async () => {
      setArchivedCursors([null])
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['organizations', subject] }),
        queryClient.invalidateQueries({ queryKey: ['archived-organizations', subject] }),
      ])
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412)
        await queryClient.invalidateQueries({ queryKey: ['archived-organizations', subject] })
    },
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
  if (unregistered && emailVerified === false) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Check your email</Typography>
      <VerificationHelp action="creating your organization" signup />
    </Stack>
  )
  const submit = (event: FormEvent) => {
    event.preventDefault()
    create.mutate()
  }
  return (
    <Stack spacing={4}>
      <Stack spacing={1}>
        <Typography component="h1" variant="h4">{unregistered ? 'Set up your organization' : 'Organizations'}</Typography>
        <Typography color="text.secondary">{unregistered ? 'Choose a name to get started. You can invite people after setup.' : 'Choose an organization to view its members and invite people.'}</Typography>
        {!unregistered && <Button variant="contained" startIcon={<Add />} onClick={() => setCreateOpen(true)} sx={{ alignSelf: 'flex-start' }}>Create organization</Button>}
      </Stack>
      {!unregistered && <Stack component="form" direction={{ xs: 'column', sm: 'row' }} spacing={1} onSubmit={(event) => {
        event.preventDefault()
        setCursors([null])
        setSearch(searchInput.trim())
      }}>
        <TextField label="Search organizations by name or ID" value={searchInput} onChange={(event) => setSearchInput(event.target.value)} size="small"
          slotProps={{ htmlInput: { maxLength: 320 } }} />
        <Button type="submit">Search</Button>
      </Stack>}
      {organizations.isLoading && profile.isSuccess && <CircularProgress aria-label="Loading organizations" />}
      {organizations.error && <ErrorAlert error={organizations.error} />}
      {organizations.data && (organizations.data.items.length ? (
        <List aria-label="Your organizations" disablePadding sx={{ display: 'grid', gap: 1 }}>
          {organizations.data.items.map((organization) => (
            <ListItem key={organization.id} disablePadding sx={{ border: 1, borderColor: 'divider', borderRadius: 2, flexWrap: 'wrap' }}>
              <ListItemButton component={Link} to={`/organizations/${organization.id}`} sx={{ gap: 2, minWidth: 0 }}>
                <ListItemText primary={organization.name} />
                <Chip label={organization.role} size="small" variant="outlined" />
              </ListItemButton>
              <OrganizationId id={organization.id} showFull={organizations.data.items.some((other) =>
                other.id !== organization.id && formatOrganizationId(other.id) === formatOrganizationId(organization.id))} />
            </ListItem>
          ))}
        </List>
      ) : <Typography>{search ? 'No organizations match your search.' : "You don't have any available organizations."}</Typography>)}
      <Stack direction="row" spacing={1}>
        {cursors.length > 1 && <Button onClick={() => setCursors((previous) => previous.slice(0, -1))}>Previous organizations</Button>}
        {organizations.data?.nextCursor && <Button onClick={() => setCursors((previous) => [...previous, organizations.data!.nextCursor])}>Next organizations</Button>}
      </Stack>
      {archived.isLoading && profile.isSuccess && <CircularProgress aria-label="Loading archived organizations" />}
      {archived.error && <ErrorAlert error={archived.error} />}
      {archived.data && (archived.data.items.length > 0 || archivedCursors.length > 1) && (
        <Paper component="section" aria-labelledby="archived-heading" variant="outlined" sx={{ p: 2 }}>
          <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
            <Typography id="archived-heading" component="h2" variant="h6">Archived organizations</Typography>
            <Typography>Archived organizations retain their data and can be restored by their owner.</Typography>
            {deletionCapability.data === false && <Typography>Automatic deletion is not configured.</Typography>}
            {deletionCapability.data === true && <Typography>Organizations with a recorded archive date become eligible for permanent deletion after 30 days. Older archives without an archive date are retained.</Typography>}
            {deletionCapability.error && <Alert severity="warning">Could not check whether automatic deletion is enabled.</Alert>}
            {restore.error && <ErrorAlert error={restore.error} />}
            {archived.data.items.length === 0 && <Typography>No archived organizations on this page.</Typography>}
            {archived.data.items.map((organization) => (
              <Stack key={organization.id} direction="row" spacing={2} sx={{ alignItems: 'center' }}>
                <Typography>{organization.name}</Typography>
                <Button disabled={restore.isPending} onClick={() => restore.mutate(organization)}>Restore</Button>
              </Stack>
            ))}
            <Stack direction="row" spacing={1}>
              {archivedCursors.length > 1 && <Button onClick={() => setArchivedCursors((previous) => previous.slice(0, -1))}>Previous archived organizations</Button>}
              {archived.data.nextCursor && <Button onClick={() => setArchivedCursors((previous) => [...previous, archived.data!.nextCursor])}>Next archived organizations</Button>}
            </Stack>
          </Stack>
        </Paper>
      )}
      {unregistered ? (
      <Paper component="section" aria-labelledby="create-organization-heading" variant="outlined" sx={{ p: { xs: 2, sm: 3 }, bgcolor: 'background.default' }}>
        <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
          <Typography id="create-organization-heading" component="h2" variant="h6">Create your organization</Typography>
          {(emailVerified !== true || isEmailNotVerified(create.error)) && <VerificationHelp action="creating your organization" />}
          <TextField label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} sx={{ width: '100%', maxWidth: 400 }} />
          {create.error && <ErrorAlert error={create.error} />}
          <Button type="submit" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
        </Stack>
      </Paper>
      ) : (
        <Dialog open={createOpen} onClose={() => setCreateOpen(false)} aria-labelledby="create-dialog-title" fullWidth maxWidth="sm">
          <DialogTitle id="create-dialog-title">Create organization</DialogTitle>
          <DialogContent>
            <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
              <TextField autoFocus label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} fullWidth />
              {create.error && <ErrorAlert error={create.error} />}
              <Stack direction="row" spacing={1}>
                <Button type="submit" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
                <Button onClick={() => setCreateOpen(false)}>Cancel</Button>
              </Stack>
            </Stack>
          </DialogContent>
        </Dialog>
      )}
    </Stack>
  )
}
