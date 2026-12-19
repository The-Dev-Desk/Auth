import PersonAddOutlined from '@mui/icons-material/PersonAddOutlined'
import { Alert, Box, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, InputAdornment, MenuItem, Stack, Tab, Tabs, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { LoadingState } from '../../shared/LoadingState'
import { delegableRoles } from './delegableRoles'
import { MemberTable, OrganizationAdministration } from './OrganizationAdministration'
import { OrganizationId } from './OrganizationId'
import { activeOrganizationSection, sectionLabels } from './organizationSections'
import { SearchIndicator } from './SearchIndicator'
import { usePagedSearch } from './usePagedSearch'

const roleDescriptions: Record<string, string> = {
  Admin: 'Manages organization details, members and invitations. Only the owner can transfer ownership or archive the organization.',
  Member: 'Can access the organization. Product access is managed separately.',
}

export function OrganizationPage({ api, subject }: { api: ApiRequest; subject: string }) {
  const { organizationId = '' } = useParams()
  const queryClient = useQueryClient()
  const [email, setEmail] = useState('')
  const [roleId, setRoleId] = useState('')
  const [sent, setSent] = useState<{ revision: number; locationKey: string } | null>(null)
  const [inviteOpen, setInviteOpen] = useState(false)
  const location = useLocation()
  const [navigation, setNavigation] = useState(() => ({ key: location.key, revision: 0 }))
  if (navigation.key !== location.key)
    setNavigation({ key: location.key, revision: navigation.revision + 1 })
  const memberSearch = usePagedSearch()
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedSection = searchParams.get('section')
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const selected = organization.data
  const roles = useQuery({
    queryKey: ['roles', subject, organizationId],
    queryFn: () => api<Role[]>('/roles', { tenantId: organizationId }),
    enabled: Boolean(selected),
  })
  const actorRole = roles.data?.find((role) => role.code === selected?.role)
  const activeTab = activeOrganizationSection(requestedSection, actorRole?.permissions ?? [])
  const users = useQuery({
    queryKey: ['users', subject, organizationId, memberSearch.search, memberSearch.cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'email', search: memberSearch.search })
      if (memberSearch.cursor) params.set('cursor', memberSearch.cursor)
      return api<Page<TenantUser>>(`/users?${params}`, { tenantId: organizationId, signal })
    },
    enabled: Boolean(selected) && Boolean(roles.data) && activeTab === 'members' && !memberSearch.isDebouncing,
    staleTime: 15_000,
  })
  const assignableRoles = delegableRoles(roles.data ?? [], actorRole?.permissions ?? [])
  const selectedRole = assignableRoles.find((role) => role.id === roleId)
  const canInvite = actorRole?.permissions.includes('invitation.write') ?? false
  const capabilities = useQuery({
    queryKey: ['capabilities', subject],
    queryFn: async () => {
      const result = await api<{ invitationsEnabled?: unknown; ssoSetup?: unknown }>('/capabilities')
      if (typeof result?.invitationsEnabled !== 'boolean') throw new Error('Invalid capabilities response')
      return { invitationsEnabled: result.invitationsEnabled, ssoSetup: result.ssoSetup === true }
    },
    enabled: canInvite || Boolean(actorRole?.permissions.includes('invitation.read')) || Boolean(actorRole?.permissions.includes('organization.write')),
  })
  const invitation = useMutation({
    mutationFn: async (_origin: { revision: number; locationKey: string }) => {
      const normalizedEmail = email.trim()
      const pending = pendingRequest(`invitation.${subject}.${organizationId}`, JSON.stringify([normalizedEmail, roleId]), () => ({
        email: normalizedEmail,
        roleId,
        expiresAt: new Date(Date.now() + 6 * 24 * 60 * 60 * 1000).toISOString(),
      }))
      await api('/invitations', { method: 'POST', tenantId: organizationId, body: pending.body, idempotencyKey: pending.key })
      sessionStorage.removeItem(pending.storageKey)
    },
    onSuccess: async (_, origin) => {
      setEmail(''); setRoleId(''); setSent(origin); setInviteOpen(false)
      await Promise.all(['invitations', 'audit'].map(
        (key) => queryClient.invalidateQueries({ queryKey: [key, subject, organizationId] }),
      ))
    },
  })
  const retryMembershipLimit = () => void queryClient.refetchQueries({
    queryKey: ['memberships', subject, organizationId],
    predicate: (query) => query.state.error instanceof ApiError && query.state.error.status === 429,
  })

  if (organization.isLoading) return <LoadingState label="Loading organization" />
  if (organization.error instanceof ApiError && organization.error.status === 404) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  if (organization.error) return <ErrorAlert error={organization.error} />
  if (!selected) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  if (roles.isLoading) return <LoadingState label="Loading organization permissions" />
  if (roles.error) return <ErrorAlert error={roles.error} onRetry={() => void roles.refetch()} />
  if (!activeTab) return <Navigate to={`/organizations/${organizationId}`} replace />
  const rateLimits = [
    activeTab === 'members' ? users.error : null,
    activeTab === 'members' || activeTab === 'invitations' ? capabilities.error : null,
  ].filter((error): error is ApiError => error instanceof ApiError && error.status === 429)
  if (rateLimits.length > 1) {
    const error = rateLimits.reduce((latest, current) => (current.retryAt ?? 0) > (latest.retryAt ?? 0) ? current : latest)
    return <ErrorAlert error={error} onRetry={() => {
      if (activeTab === 'members' && users.error instanceof ApiError && users.error.status === 429) void users.refetch()
      if (capabilities.error instanceof ApiError && capabilities.error.status === 429) void capabilities.refetch()
      retryMembershipLimit()
    }} />
  }
  const permissions = actorRole?.permissions ?? []
  const memberArea = activeTab === 'members' || activeTab === 'invitations'
  const showMemberTabs = memberArea && permissions.includes('user.read') && permissions.includes('invitation.read')
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!selectedRole) return
    setSent(null)
    invitation.mutate({ revision: navigation.revision, locationKey: location.key })
  }
  return (
    <Stack spacing={3}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ justifyContent: 'space-between', alignItems: { xs: 'flex-start', sm: 'center' } }}>
        <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
          <Typography component="h1" variant="h4" sx={{ fontSize: { xs: '1.75rem', sm: '2.125rem' } }}>{sectionLabels[activeTab]}</Typography>
          {activeTab === 'settings' && <Stack direction="row" spacing={2} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
            <Typography sx={{ fontWeight: 600, overflowWrap: 'anywhere', minWidth: 0, maxWidth: '100%' }}>{selected.name}</Typography>
            <OrganizationId id={selected.id} />
          </Stack>}
        </Stack>
        {memberArea && <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          {canInvite && capabilities.data?.invitationsEnabled === true &&
            <Button variant="contained" startIcon={<PersonAddOutlined />} onClick={() => { setSent(null); invitation.reset(); setInviteOpen(true) }}>Invite user</Button>}
        </Stack>}
      </Stack>
      {sent && sent.locationKey === location.key && sent.revision === navigation.revision && memberArea &&
        <Alert severity="success" onClose={() => setSent(null)}>Invitation queued for delivery. If it doesn’t arrive, ask them to check spam.</Alert>}
      {showMemberTabs && <>
        <Tabs value={activeTab} onChange={(_, value: 'members' | 'invitations') => {
          const next = new URLSearchParams(searchParams)
          next.set('section', value)
          setSent(null)
          setSearchParams(next)
        }} aria-label="Member management" sx={{ borderBottom: 1, borderColor: 'divider' }}>
          <Tab value="members" label="Members" id="member-tab-members" aria-controls="member-panel-members" />
          <Tab value="invitations" label="Invitations" id="member-tab-invitations" aria-controls="member-panel-invitations" />
        </Tabs>
        <Box role="tabpanel" hidden id={`member-panel-${activeTab === 'members' ? 'invitations' : 'members'}`}
          aria-labelledby={`member-tab-${activeTab === 'members' ? 'invitations' : 'members'}`} />
      </>}
      <Box {...(showMemberTabs ? { role: 'tabpanel', id: `member-panel-${activeTab}`, 'aria-labelledby': `member-tab-${activeTab}`, tabIndex: 0 } : {})}>
      {activeTab === 'members' && (
      <Box component="section" aria-labelledby="members-heading">
        <Typography id="members-heading" component="h2" variant="h5">Current members</Typography>
        <Typography color="text.secondary" sx={{ mt: 0.5, mb: 2 }}>View and manage the people in this organization.</Typography>
        <TextField label="Search members by email" value={memberSearch.input} onChange={(event) => memberSearch.setInput(event.target.value)} size="small"
          slotProps={{ htmlInput: { maxLength: 320 }, input: { startAdornment: <InputAdornment position="start">
            <SearchIndicator loading={memberSearch.isDebouncing || users.isFetching} label="Loading members" />
          </InputAdornment> } }} sx={{ mb: 2, width: '100%', maxWidth: 400 }} />
        {!memberSearch.isDebouncing && users.error && <ErrorAlert error={users.error} onRetry={() => {
          void users.refetch()
          if (users.error instanceof ApiError && users.error.status === 429) retryMembershipLimit()
        }} />}
        {!memberSearch.isDebouncing && users.data && (users.data.items.length === 0 ? (
          <Typography color="text.secondary">{memberSearch.search ? 'No members match your search.' : 'No members are available to display.'}</Typography>
        ) : (
          <MemberTable api={api} subject={subject} organization={selected} roles={roles.data ?? []}
            permissions={permissions} users={users.data.items}
            suppressRateLimitError={[users.error, capabilities.error].some((error) => error instanceof ApiError && error.status === 429)} />
        ))}
        <Stack direction="row" spacing={1}>
          {!memberSearch.isDebouncing && memberSearch.hasPrevious && <Button onClick={memberSearch.previous}>Previous members</Button>}
          {!memberSearch.isDebouncing && users.data?.nextCursor && <Button onClick={() => memberSearch.next(users.data!.nextCursor!)}>Next members</Button>}
        </Stack>
      </Box>
      )}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.isLoading && <CircularProgress aria-label="Checking invitation availability" />}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.error &&
        (capabilities.error instanceof ApiError && capabilities.error.status === 429
          ? <ErrorAlert error={capabilities.error} onRetry={() => { void capabilities.refetch(); retryMembershipLimit() }} />
          : <Alert severity="error">Could not check whether invitations are available. Refresh the page or contact support.</Alert>)}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.data?.invitationsEnabled === false && <Alert severity="info">Invitations are not available in this environment.</Alert>}
      {activeTab !== 'members' && actorRole && (
        <OrganizationAdministration api={api} subject={subject} organization={selected} roles={roles.data ?? []}
          permissions={permissions} users={users.data?.items ?? []} section={activeTab}
          invitationsEnabled={capabilities.data?.invitationsEnabled === true} ssoSetupEnabled={capabilities.data?.ssoSetup === true} />
      )}
      </Box>
      {canInvite && capabilities.data?.invitationsEnabled === true && (
        <Dialog open={inviteOpen} onClose={() => { if (!invitation.isPending) setInviteOpen(false) }} aria-labelledby="invite-heading" aria-describedby="invite-description"
          fullWidth maxWidth="sm" sx={{ '@media (max-width:599.95px)': { '& .MuiDialog-paper': { width: 'calc(100% - 32px)', maxWidth: 'calc(100% - 32px)' } } }}>
          <DialogTitle id="invite-heading">Invite a user</DialogTitle>
          <DialogContent>
          <Stack component="form" id="invite-form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
            <DialogContentText id="invite-description">The invitation expires in six days. They must use the email address that received it.</DialogContentText>
            <TextField label="Email" type="email" required value={email} onChange={(event) => { setEmail(event.target.value); setSent(null) }} sx={{ width: '100%', maxWidth: 400 }} />
            <TextField select label="Role" required value={selectedRole ? roleId : ''} onChange={(event) => { setRoleId(event.target.value); setSent(null) }}
              slotProps={{ select: { 'aria-describedby': 'invitation-role-help' } }} sx={{ width: '100%', maxWidth: 400 }}>
              {assignableRoles.map((role) => <MenuItem key={role.id} value={role.id}>{role.code}</MenuItem>)}
            </TextField>
            <Stack id="invitation-role-help" spacing={1.5}>
              {assignableRoles.filter((role) => roleDescriptions[role.code]).map((role) => (
                <Typography key={role.id} variant="body2" sx={{ color: 'text.secondary', '& strong': { color: 'text.primary' } }}>
                  <strong>{role.code}:</strong> {roleDescriptions[role.code]}
                </Typography>
              ))}
            </Stack>
            {invitation.error && (invitation.error instanceof ApiError && invitation.error.status === 404 ? (
              <Alert severity="error">Invitations are unavailable or your access has changed. Contact your administrator.</Alert>
            ) : <ErrorAlert error={invitation.error} />)}
          </Stack>
          </DialogContent>
          <DialogActions>
            <Button disabled={invitation.isPending} onClick={() => setInviteOpen(false)}>Cancel</Button>
            <Button type="submit" form="invite-form" variant="contained" disabled={invitation.isPending || !email.trim() || !selectedRole}>{invitation.isPending ? 'Inviting…' : 'Send invitation'}</Button>
          </DialogActions>
        </Dialog>
      )}
    </Stack>
  )
}
