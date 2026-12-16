import Add from '@mui/icons-material/Add'
import SearchOutlined from '@mui/icons-material/SearchOutlined'
import { Alert, Button, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, InputAdornment, List, ListItem, ListItemButton, ListItemText, Paper, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest, type Organization, type Page } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { formatOrganizationId } from './formatOrganizationId'
import { OrganizationId } from './OrganizationId'
import { roleLabel } from './roleLabel'
import { usePagedSearch } from './usePagedSearch'

type ArchivedOrganization = { id: string; name: string; version: number }

export function Organizations({ api, subject, email, emailVerified, verificationContinued = false, onVerificationWaitChange, onOnboardingTransitionChange }: {
  api: ApiRequest; subject: string; email?: string; emailVerified: boolean | undefined; verificationContinued?: boolean
  onVerificationWaitChange?: (waiting: boolean) => void
  onOnboardingTransitionChange?: (loading: boolean) => void
}) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [completingOnboarding, setCompletingOnboarding] = useState(false)
  const search = usePagedSearch()
  const [archivedCursors, setArchivedCursors] = useState<(string | null)[]>([null])
  const archivedCursor = archivedCursors[archivedCursors.length - 1]
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => api<{ id: string }>('/me'),
  })
  const unregistered = profile.error instanceof ApiError && profile.error.status === 404 &&
    profile.error.problemType === 'urn:identity:errors:user-inaccessible'
  const waitingForVerification = unregistered && emailVerified === false && !verificationContinued
  useEffect(() => {
    onVerificationWaitChange?.(waitingForVerification)
    return () => onVerificationWaitChange?.(false)
  }, [onVerificationWaitChange, waitingForVerification])
  const organizations = useQuery({
    queryKey: ['organizations', subject, 'list', search.search, search.cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'name', search: search.search })
      if (search.cursor) params.set('cursor', search.cursor)
      return api<Page<Organization>>(`/me/organizations?${params}`, { signal })
    },
    enabled: profile.isSuccess && !completingOnboarding && !search.isDebouncing,
    staleTime: 15_000,
  })
  const archived = useQuery({
    queryKey: ['archived-organizations', subject, archivedCursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25' })
      if (archivedCursor) params.set('cursor', archivedCursor)
      return api<Page<ArchivedOrganization>>(`/me/archived-organizations?${params}`)
    },
    enabled: profile.isSuccess && !completingOnboarding,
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
    mutationKey: ['organization-create', subject],
    mutationFn: async () => {
      const organizationName = name.trim()
      const pending = pendingRequest(`organization.${subject}`, JSON.stringify([unregistered, organizationName]), () => ({ organizationName }))
      const result = await api<{ organizationId: string }>(unregistered ? '/onboarding/organizations' : '/organizations', {
        method: 'POST', body: pending.body, idempotencyKey: pending.key,
      })
      sessionStorage.removeItem(pending.storageKey)
      return { ...result, onboarding: unregistered }
    },
    onSuccess: async (result) => {
      if (result.onboarding) setCompletingOnboarding(true)
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`)
    },
  })

  const onboardingLoading = completingOnboarding || (unregistered && create.isPending)
  useEffect(() => {
    onOnboardingTransitionChange?.(onboardingLoading)
    return () => onOnboardingTransitionChange?.(false)
  }, [onOnboardingTransitionChange, onboardingLoading])

  if (onboardingLoading) return <TransitionLoading label={completingOnboarding ? 'Opening your organization' : 'Creating your organization'} />
  if (profile.isLoading) return <TransitionLoading label="Getting things ready" />
  if (profile.error && !unregistered) return <ErrorAlert error={profile.error} />
  if (waitingForVerification) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Verify your email</Typography>
      <VerificationHelp action="creating your organization" signup email={email} />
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
        <Typography color="text.secondary">{unregistered ? 'Choose a name for your organization. You’ll be its owner and can invite people after setup.' : 'Choose an organization to view its members and invite people.'}</Typography>
        {unregistered && verificationContinued && email && <Typography color="text.secondary">Signed in as {email}.</Typography>}
        {unregistered && verificationContinued && <Alert severity="info">Have an invitation? Open the invitation email again to join your organization.</Alert>}
        {!unregistered && <Button variant="contained" startIcon={<Add />} onClick={() => setCreateOpen(true)} sx={{ alignSelf: 'flex-start' }}>Create organization</Button>}
      </Stack>
      {!unregistered && <TextField label="Search organizations by name or ID" value={search.input} onChange={(event) => search.setInput(event.target.value)} size="small"
        slotProps={{ htmlInput: { maxLength: 320 }, input: { startAdornment: <InputAdornment position="start"><SearchOutlined aria-hidden="true" /></InputAdornment> } }} sx={{ width: '100%', maxWidth: 400 }} />}
      {(search.isDebouncing || (organizations.isLoading && profile.isSuccess)) && <CircularProgress aria-label="Loading organizations" />}
      {!search.isDebouncing && organizations.error && <ErrorAlert error={organizations.error} onRetry={() => void organizations.refetch()} />}
      {!search.isDebouncing && organizations.data && (organizations.data.items.length ? (
        <List aria-label="Your organizations" disablePadding sx={{ display: 'grid', gap: 1 }}>
          {organizations.data.items.map((organization) => (
            <ListItem key={organization.id} disablePadding sx={{ border: 1, borderColor: 'divider', borderRadius: 2, flexWrap: 'wrap', overflow: 'hidden' }}>
              <ListItemButton component={Link} to={`/organizations/${organization.id}`} sx={{ gap: 2, minWidth: 0 }}>
                <ListItemText primary={organization.name} sx={{ overflowWrap: 'anywhere' }} />
                <Chip label={roleLabel(organization.role)} size="small" variant="outlined" />
              </ListItemButton>
              <OrganizationId id={organization.id} showFull={organizations.data.items.some((other) =>
                other.id !== organization.id && formatOrganizationId(other.id) === formatOrganizationId(organization.id))} />
            </ListItem>
          ))}
        </List>
      ) : <Typography>{search.search ? 'No organizations match your search.' : "You don't have any available organizations."}</Typography>)}
      {!unregistered && <Stack direction="row" spacing={1}>
        {!search.isDebouncing && search.hasPrevious && <Button onClick={search.previous}>Previous organizations</Button>}
        {!search.isDebouncing && organizations.data?.nextCursor && <Button onClick={() => search.next(organizations.data!.nextCursor!)}>Next organizations</Button>}
      </Stack>}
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
        <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
          {isEmailNotVerified(create.error) && <Alert severity="warning">Your email isn’t verified yet.</Alert>}
          {((emailVerified !== true && !verificationContinued) || isEmailNotVerified(create.error)) && <VerificationHelp action="creating your organization" />}
          <TextField label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} sx={{ width: '100%', maxWidth: 400 }} />
          {create.error && !isEmailNotVerified(create.error) && <ErrorAlert error={create.error} />}
          <Button type="submit" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
        </Stack>
      ) : (
        <Dialog open={createOpen} onClose={() => { if (!create.isPending) setCreateOpen(false) }} aria-labelledby="create-dialog-title" fullWidth maxWidth="sm">
          <DialogTitle id="create-dialog-title">Create organization</DialogTitle>
          <DialogContent>
            <Stack component="form" id="create-organization-form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
              <TextField autoFocus label="Organization name" required slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => setName(event.target.value)} fullWidth />
              {create.error && <ErrorAlert error={create.error} />}
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button disabled={create.isPending} onClick={() => setCreateOpen(false)}>Cancel</Button>
            <Button type="submit" form="create-organization-form" variant="contained" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Creating…' : 'Create organization'}</Button>
          </DialogActions>
        </Dialog>
      )}
    </Stack>
  )
}
