import Add from '@mui/icons-material/Add'
import { Alert, Button, Checkbox, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, InputAdornment, List, ListItem, ListItemButton, ListItemText, Paper, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ApiError, isEmailNotVerified, type ApiRequest, type Organization, type Page } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { VerificationHelp } from '../onboarding/VerificationHelp'
import { getAccountProfile } from '../account/accountProfile'
import { formatOrganizationId } from './formatOrganizationId'
import { OrganizationId } from './OrganizationId'
import { RoleBadge } from './RoleBadge'
import { SearchIndicator } from './SearchIndicator'
import { usePagedSearch } from './usePagedSearch'

type ArchivedOrganization = { id: string; name: string; version: number }
type CreationAttempt = { key: string; organizationName: string; description?: string | null; onboarding: boolean; expiresAt: string; organizationId: string | null }
type AttemptResponse = { attempt: CreationAttempt | null; started?: boolean | null }

function sameOrganizationName(first: string, second: string) {
  const normalize = (value: string) => value.trim().replace(/\s+/g, ' ').toUpperCase()
  return normalize(first) === normalize(second)
}

export function Organizations({ api, subject, email, emailVerified, verificationContinued = false, createRequested = false, onVerificationWaitChange, onOnboardingTransitionChange }: {
  api: ApiRequest; subject: string; email?: string; emailVerified: boolean | undefined; verificationContinued?: boolean
  createRequested?: boolean
  onVerificationWaitChange?: (waiting: boolean) => void
  onOnboardingTransitionChange?: (loading: boolean) => void
}) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [unconfirmedAttempt, setUnconfirmedAttempt] = useState<string | null>(null)
  const [confirmedDuplicate, setConfirmedDuplicate] = useState<string | null>(null)
  const [concurrentAttempt, setConcurrentAttempt] = useState<string | null>(null)
  const [createOpen, setCreateOpen] = useState(false)
  const [completingOnboarding, setCompletingOnboarding] = useState(false)
  const [openingOrganization, setOpeningOrganization] = useState(false)
  const search = usePagedSearch()
  const [archivedCursors, setArchivedCursors] = useState<(string | null)[]>([null])
  const archivedCursor = archivedCursors[archivedCursors.length - 1]
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => getAccountProfile(api, !createRequested && (emailVerified !== false || verificationContinued)),
    retry: false,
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
    enabled: profile.isSuccess && !completingOnboarding && !createRequested && !search.isDebouncing,
    staleTime: 15_000,
  })
  const archived = useQuery({
    queryKey: ['archived-organizations', subject, archivedCursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25' })
      if (archivedCursor) params.set('cursor', archivedCursor)
      return api<Page<ArchivedOrganization>>(`/me/archived-organizations?${params}`)
    },
    enabled: profile.isSuccess && !completingOnboarding && !createRequested,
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
  const attemptKey = ['organization-creation-attempt', subject]
  const attempt = useQuery({
    queryKey: attemptKey,
    queryFn: async () => {
      const response = await api<AttemptResponse>('/organization-creation-attempt')
      if (!response || !('attempt' in response)) throw new Error('Invalid organization creation recovery response')
      return response
    },
    enabled: !waitingForVerification && (createRequested || createOpen || (unregistered && verificationContinued)) &&
      (profile.isSuccess || unregistered),
    staleTime: 0,
    retry: false,
  })
  const closeAttempt = useMutation({
    mutationFn: (current: CreationAttempt) => api(`/organization-creation-attempt/${encodeURIComponent(current.key)}?completed=${current.organizationId !== null}`, {
      method: 'DELETE',
    }),
    onSuccess: () => {
      queryClient.setQueryData<AttemptResponse>(attemptKey, { attempt: null })
      setUnconfirmedAttempt(null)
      create.reset()
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 409) await attempt.refetch()
    },
  })
  const create = useMutation({
    mutationKey: ['organization-create', subject],
    mutationFn: async () => {
      const organizationName = name.trim()
      const descriptionValue = description.trim()
      const previous = attempt.data?.attempt
      const current = previous?.organizationId ? null : previous
      if (previous?.organizationId && sameOrganizationName(organizationName, previous.organizationName) &&
          confirmedDuplicate !== previous.key)
        throw new Error('Confirm that you want to create a separate organization with this name.')
      if (!current && descriptionValue) {
        const capabilities = await api<{ organizationDescriptions?: unknown }>('/capabilities')
        if (capabilities.organizationDescriptions !== true)
          throw new Error('Organization descriptions are not supported by this service yet. Try again after it is updated.')
      }
      if (previous?.organizationId) {
        try {
          await api(`/organization-creation-attempt/${encodeURIComponent(previous.key)}?completed=true`, { method: 'DELETE' })
        } catch (error) {
          if (error instanceof ApiError && error.status === 409) await attempt.refetch()
          throw error
        }
        queryClient.setQueryData<AttemptResponse>(attemptKey, { attempt: null })
        setConfirmedDuplicate(null)
        setConcurrentAttempt(null)
      }
      const startResponse = current ? null : await api<AttemptResponse>('/organization-creation-attempt', {
        method: 'POST', body: { organizationName, ...(descriptionValue ? { description: descriptionValue } : {}) },
      })
      if (startResponse && typeof startResponse.started !== 'boolean') throw new Error('Invalid organization creation recovery response')
      const started = current ?? startResponse?.attempt
      if (!started) throw new Error('Invalid organization creation recovery response')
      queryClient.setQueryData<AttemptResponse>(attemptKey, { attempt: started })
      if (startResponse && !startResponse.started) {
        setConcurrentAttempt(started.key)
        return null
      }
      if (startResponse && descriptionValue && started.description !== descriptionValue) {
        setUnconfirmedAttempt(started.key)
        try {
          await api(`/organization-creation-attempt/${encodeURIComponent(started.key)}?completed=false`, { method: 'DELETE' })
        } catch (error) {
          throw new Error('The server could not save the description or discard setup. Discard this setup before trying again.', { cause: error })
        }
        setUnconfirmedAttempt(null)
        queryClient.setQueryData<AttemptResponse>(attemptKey, { attempt: null })
        throw new Error('The server could not save the organization description. The setup was discarded; try again after the service is updated.')
      }
      if (started.organizationId) return { organizationId: started.organizationId, onboarding: started.onboarding }
      const result = await api<{ organizationId: string }>(started.onboarding ? '/onboarding/organizations' : '/organizations', {
        method: 'POST', body: { organizationName: started.organizationName, ...(started.description ? { description: started.description } : {}) }, idempotencyKey: started.key,
      })
      queryClient.setQueryData<AttemptResponse>(attemptKey, { attempt: { ...started, organizationId: result.organizationId } })
      return { ...result, onboarding: started.onboarding }
    },
    onSuccess: async (result) => {
      if (!result) return
      setOpeningOrganization(true)
      if (result.onboarding) setCompletingOnboarding(true)
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`)
    },
    onError: async (error) => {
      setOpeningOrganization(false)
      if (error instanceof ApiError && error.problemType === 'urn:identity:errors:organization-attempt-closed')
        await attempt.refetch()
    },
  })

  const creationInProgress = create.isPending || openingOrganization
  const onboardingLoading = completingOnboarding || (unregistered && creationInProgress)
  useEffect(() => {
    onOnboardingTransitionChange?.(onboardingLoading)
    return () => onOnboardingTransitionChange?.(false)
  }, [onOnboardingTransitionChange, onboardingLoading])

  if (onboardingLoading) return <TransitionLoading label={completingOnboarding ? 'Opening your organization' : 'Creating your organization'} />
  if (profile.isLoading) return <TransitionLoading label="Getting things ready" />
  if (profile.error instanceof ApiError && profile.error.problemType === 'urn:identity:errors:organization-attempt-pending') return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Alert severity="info">You have an unfinished organization setup. Continue or cancel it before creating your account.</Alert>
      <Button component={Link} to="/create-organization" variant="contained">Continue setup</Button>
    </Stack>
  )
  if (isEmailNotVerified(profile.error)) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Verify your email</Typography>
      <VerificationHelp action="creating your account" signup email={email} />
      <Button onClick={() => void profile.refetch()}>Check again</Button>
    </Stack>
  )
  if (profile.error instanceof ApiError && profile.error.problemType === 'urn:identity:errors:email-already-registered') return (
    <Stack role="alert" spacing={1.5}>
      <Typography component="h1" variant="h4">We couldn't connect your account</Typography>
      <Typography color="text.secondary">
        This email is already linked to an account. Sign in with your original account, or contact support if you need help.
      </Typography>
    </Stack>
  )
  if (profile.error && !unregistered) return <ErrorAlert error={profile.error} />
  if (waitingForVerification) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Verify your email</Typography>
      <VerificationHelp action="creating your organization" signup email={email} />
    </Stack>
  )
  if (unregistered && !createRequested && !verificationContinued) return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Get started</Typography>
      <Typography>To join an organization, open your invitation email. To create your own, start organization setup.</Typography>
      <Button component={Link} to="/create-organization" variant="contained">Create organization</Button>
    </Stack>
  )
  const submit = (event: FormEvent) => {
    event.preventDefault()
    create.mutate()
  }
  const currentAttempt = attempt.data?.attempt
  const duplicateName = Boolean(currentAttempt?.organizationId && name.trim() &&
    sameOrganizationName(name, currentAttempt.organizationName))
  const duplicateConfirmed = duplicateName && confirmedDuplicate === currentAttempt?.key
  const showCreateFields = !creationInProgress && attempt.isSuccess && (!currentAttempt || Boolean(currentAttempt.organizationId))
  const noOrganizations = organizations.isSuccess && !search.isDebouncing && !search.search && !search.hasPrevious &&
    organizations.data.items.length === 0 && !organizations.data.nextCursor
  const sharedReadLimit = !search.isDebouncing &&
    organizations.error instanceof ApiError && organizations.error.status === 429 &&
    archived.error instanceof ApiError && archived.error.status === 429
      ? (archived.error.retryAt ?? 0) > (organizations.error.retryAt ?? 0) ? archived.error : organizations.error
      : null
  const attemptContent = creationInProgress ? <Stack direction="row" spacing={1} role="status" sx={{ alignItems: 'center' }}>
    <CircularProgress size={20} aria-hidden="true" /><Typography>Creating your organization…</Typography>
  </Stack> : attempt.isLoading ? <CircularProgress aria-label="Checking organization setup" /> :
    attempt.error ? <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
      <ErrorAlert error={attempt.error} onRetry={() => void attempt.refetch()} />
      {!(attempt.error instanceof ApiError && attempt.error.status === 429) &&
        <Button onClick={() => void attempt.refetch()}>Retry checking setup</Button>}
    </Stack> :
      currentAttempt?.organizationId && (duplicateName || currentAttempt.key === concurrentAttempt) ? (
        <Alert severity="warning">
          {duplicateName
            ? `An organization named ${currentAttempt.organizationName} was already created.`
            : `Another setup completed for ${currentAttempt.organizationName}. Review it before trying again.`}{' '}
          <Button component={Link} to={`/organizations/${currentAttempt.organizationId}`}>Open organization</Button>
        </Alert>
      ) : currentAttempt && !currentAttempt.organizationId ? (
        <Alert severity="info">
          <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
            <Typography>
              Continue your existing setup: {currentAttempt.organizationName}
            </Typography>
            {currentAttempt.description && <Typography variant="body2" sx={{ whiteSpace: 'pre-line' }}>{currentAttempt.description}</Typography>}
            <Typography variant="body2">Interrupted setup can be recovered for 30 days. After that, check your organizations before starting again.</Typography>
            <Stack direction="row" spacing={1}>
              <Button onClick={() => create.mutate()} disabled={create.isPending || closeAttempt.isPending || currentAttempt.key === unconfirmedAttempt}>Resume setup</Button>
              <Button onClick={() => closeAttempt.mutate(currentAttempt)} disabled={create.isPending || closeAttempt.isPending}>
                Discard setup
              </Button>
            </Stack>
            {create.error && <ErrorAlert error={create.error} />}
            {closeAttempt.error && <ErrorAlert error={closeAttempt.error} />}
          </Stack>
        </Alert>
      ) : null
  const createFields = <>
    <TextField autoFocus={!unregistered && !createRequested} label="Organization name" required
      slotProps={{ htmlInput: { maxLength: 200 } }} value={name} onChange={(event) => {
        setName(event.target.value)
        setConfirmedDuplicate(null)
      }} fullWidth sx={unregistered || createRequested ? { maxWidth: 400 } : undefined} />
    <TextField label="Description (optional)" multiline minRows={3} slotProps={{ htmlInput: { maxLength: 1000 } }}
      value={description} onChange={(event) => setDescription(event.target.value)} fullWidth
      sx={unregistered || createRequested ? { maxWidth: 400 } : undefined} />
    {duplicateName && <FormControlLabel control={<Checkbox checked={duplicateConfirmed}
      onChange={(event) => setConfirmedDuplicate(event.target.checked ? currentAttempt?.key ?? null : null)} />}
      label="Create a separate organization with this name" />}
    {create.error && (!(unregistered || createRequested) || !isEmailNotVerified(create.error)) && <ErrorAlert error={create.error} />}
  </>
  const createDisabled = !name.trim() || attempt.isFetching || (duplicateName && !duplicateConfirmed)
  return (
    <Stack spacing={unregistered || createRequested ? 4 : 2}>
      <Stack spacing={1}>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ justifyContent: 'space-between', alignItems: { xs: 'flex-start', sm: 'center' } }}>
          <Typography component="h1" variant="h4">{unregistered || createRequested ? 'Set up your organization' : 'Organizations'}</Typography>
          {!unregistered && !createRequested && profile.isSuccess &&
            <Button variant={noOrganizations ? 'contained' : 'outlined'} startIcon={<Add />} onClick={() => setCreateOpen(true)} sx={{ flexShrink: 0 }}>
              Create organization
            </Button>}
        </Stack>
        <Typography color="text.secondary">{unregistered || createRequested ? 'Choose a name for your organization. You’ll be its owner and can invite people after setup.' : 'Choose an organization to open its workspace.'}</Typography>
        {verificationContinued && !unregistered && !createRequested && <Typography variant="body2" color="text.secondary">
          If you have an invitation, return to its tab or reopen the invitation email to join.
        </Typography>}
        {!unregistered && createRequested && !currentAttempt && <Alert severity="info">
          Already started setup? <Link to="/?select=1">Check your organizations</Link> before creating another to avoid duplicates.
        </Alert>}
        {unregistered && verificationContinued && email && <Typography color="text.secondary">Signed in as {email}.</Typography>}
        {unregistered && verificationContinued && <Alert severity="info">Have an invitation? Open the invitation email again to join your organization.</Alert>}
      </Stack>
      {!unregistered && !createRequested && (!organizations.isSuccess || Boolean(search.input || search.search || search.hasPrevious) || (organizations.data?.items.length ?? 0) > 0) &&
        <TextField label="Search organizations by name or ID" value={search.input} onChange={(event) => search.setInput(event.target.value)} size="small"
        slotProps={{ htmlInput: { maxLength: 320 }, input: { startAdornment: <InputAdornment position="start">
          <SearchIndicator loading={search.isDebouncing || organizations.isFetching} label="Loading organizations" />
        </InputAdornment> } }} sx={{ width: '100%', maxWidth: 400 }} />}
      {!createRequested && !search.isDebouncing && organizations.error && <ErrorAlert error={sharedReadLimit ?? organizations.error} onRetry={() => {
        void organizations.refetch()
        if (sharedReadLimit) void archived.refetch()
      }} />}
      {!createRequested && !search.isDebouncing && organizations.data && (organizations.data.items.length ? (
        <List aria-label="Your organizations" disablePadding sx={{ display: 'grid', gap: 1 }}>
          {organizations.data.items.map((organization) => (
            <ListItem key={organization.id} disablePadding sx={{ border: 1, borderColor: 'divider', borderRadius: 2, flexWrap: 'wrap', overflow: 'hidden' }}>
              <ListItemButton component={Link} to={`/organizations/${organization.id}`}
                aria-label={`Open ${organization.name} (${organization.role})`} sx={{ gap: 2, minWidth: 0 }}>
                <ListItemText primary={organization.name} secondary={organization.description || undefined}
                  slotProps={{ secondary: { sx: { whiteSpace: 'pre-line' } } }} sx={{ overflowWrap: 'anywhere' }} />
                <RoleBadge role={organization.role} />
                <Typography color="primary">Open</Typography>
              </ListItemButton>
              <OrganizationId id={organization.id} showFull={organizations.data.items.some((other) =>
                other.id !== organization.id && formatOrganizationId(other.id) === formatOrganizationId(organization.id))} />
            </ListItem>
          ))}
        </List>
      ) : <Typography>{search.search ? 'No organizations match your search.' : 'Create your first organization, or open an invitation email to join one.'}</Typography>)}
      {!unregistered && !createRequested && <Stack direction="row" spacing={1}>
        {!search.isDebouncing && search.hasPrevious && <Button onClick={search.previous}>Previous organizations</Button>}
        {!search.isDebouncing && organizations.data?.nextCursor && <Button onClick={() => search.next(organizations.data!.nextCursor!)}>Next organizations</Button>}
      </Stack>}
      {!createRequested && archived.isLoading && profile.isSuccess && <CircularProgress aria-label="Loading archived organizations" />}
      {!createRequested && archived.error && !sharedReadLimit && <ErrorAlert error={archived.error} onRetry={() => void archived.refetch()} />}
      {!createRequested && archived.data && (archived.data.items.length > 0 || archivedCursors.length > 1) && (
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
      {unregistered || createRequested ? (
        <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
          {isEmailNotVerified(create.error) && <Alert severity="warning">Your email isn’t verified yet.</Alert>}
          {((emailVerified !== true && !verificationContinued) || isEmailNotVerified(create.error)) && <VerificationHelp action="creating your organization" />}
          {attemptContent}
          {showCreateFields && <>
            {createFields}
            <Button type="submit" variant="contained" disabled={createDisabled}>Create organization</Button>
          </>}
        </Stack>
      ) : (
        <Dialog open={createOpen} onClose={() => { if (!creationInProgress) setCreateOpen(false) }} aria-labelledby="create-dialog-title" fullWidth maxWidth="sm">
          <DialogTitle id="create-dialog-title">Create organization</DialogTitle>
          <DialogContent>
            <Stack component="form" id="create-organization-form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
              {attemptContent}
              {showCreateFields && createFields}
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button disabled={creationInProgress} onClick={() => setCreateOpen(false)}>Cancel</Button>
            {showCreateFields && <Button type="submit" form="create-organization-form" variant="contained" disabled={createDisabled}>Create organization</Button>}
          </DialogActions>
        </Dialog>
      )}
    </Stack>
  )
}
