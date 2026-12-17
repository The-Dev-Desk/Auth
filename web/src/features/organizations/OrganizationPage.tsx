import PersonAddOutlined from '@mui/icons-material/PersonAddOutlined'
import ArrowBack from '@mui/icons-material/ArrowBack'
import SearchOutlined from '@mui/icons-material/SearchOutlined'
import { Alert, Box, Button, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, InputAdornment, MenuItem, Paper, Stack, Tab, Tabs, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { LoadingState } from '../../shared/LoadingState'
import { delegableRoles } from './delegableRoles'
import { MemberTable, OrganizationAdministration, type AdminSection } from './OrganizationAdministration'
import { OrganizationId } from './OrganizationId'
import { roleLabel } from './roleLabel'
import { usePagedSearch } from './usePagedSearch'

const permissionDescriptions: Record<string, string> = {
  'organization.read': 'view organization details',
  'organization.write': 'change organization details',
  'user.read': 'view users',
  'user.write': 'reserved user-management permission',
  'user.delete': 'remove members',
  'membership.read': 'view memberships',
  'membership.write': 'change memberships',
  'invitation.read': 'view invitations',
  'invitation.write': 'manage invitations',
  'audit.read': 'view audit records',
}

export function OrganizationPage({ api, subject }: { api: ApiRequest; subject: string }) {
  const { organizationId = '' } = useParams()
  const queryClient = useQueryClient()
  const [email, setEmail] = useState('')
  const [roleId, setRoleId] = useState('')
  const [sent, setSent] = useState(false)
  const [inviteOpen, setInviteOpen] = useState(false)
  const memberSearch = usePagedSearch()
  const [tab, setTab] = useState<'members' | AdminSection>('members')
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const selected = organization.data
  const users = useQuery({
    queryKey: ['users', subject, organizationId, memberSearch.search, memberSearch.cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'email', search: memberSearch.search })
      if (memberSearch.cursor) params.set('cursor', memberSearch.cursor)
      return api<Page<TenantUser>>(`/users?${params}`, { tenantId: organizationId, signal })
    },
    enabled: Boolean(selected) && !memberSearch.isDebouncing,
    staleTime: 15_000,
  })
  const roles = useQuery({
    queryKey: ['roles', subject, organizationId],
    queryFn: () => api<Role[]>('/roles', { tenantId: organizationId }),
    enabled: Boolean(selected),
  })
  const actorRole = roles.data?.find((role) => role.code === selected?.role)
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
    mutationFn: async () => {
      const normalizedEmail = email.trim()
      const pending = pendingRequest(`invitation.${subject}.${organizationId}`, JSON.stringify([normalizedEmail, roleId]), () => ({
        email: normalizedEmail,
        roleId,
        expiresAt: new Date(Date.now() + 6 * 24 * 60 * 60 * 1000).toISOString(),
      }))
      await api('/invitations', { method: 'POST', tenantId: organizationId, body: pending.body, idempotencyKey: pending.key })
      sessionStorage.removeItem(pending.storageKey)
    },
    onSuccess: async () => {
      setEmail(''); setRoleId(''); setSent(true); setInviteOpen(false)
      await Promise.all(['invitations', 'audit'].map(
        (key) => queryClient.invalidateQueries({ queryKey: [key, subject, organizationId] }),
      ))
    },
  })

  if (organization.isLoading) return <LoadingState label="Loading organization" />
  if (organization.error instanceof ApiError && organization.error.status === 404) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  if (organization.error) return <ErrorAlert error={organization.error} />
  if (!selected) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  const permissions = actorRole?.permissions ?? []
  const tabs: Array<'members' | AdminSection> = ['members']
  if (permissions.includes('invitation.read')) tabs.push('invitations')
  if (permissions.includes('organization.write')) tabs.push('settings')
  if (permissions.includes('audit.read')) tabs.push('activity')
  const activeTab = tabs.includes(tab) ? tab : 'members'
  const submit = (event: FormEvent) => { event.preventDefault(); if (!selectedRole) return; setSent(false); invitation.mutate() }
  return (
    <Stack spacing={3}>
      <Button component={Link} to={`/organizations/${organizationId}`} startIcon={<ArrowBack />} sx={{ alignSelf: 'flex-start', ml: -1 }}>Back to organization</Button>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ justifyContent: 'space-between', alignItems: { xs: 'flex-start', sm: 'center' } }}>
        <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
          <Typography component="h1" variant="h4" sx={{ overflowWrap: 'anywhere', fontSize: { xs: '1.75rem', sm: '2.125rem' } }}>{selected.name}</Typography>
          <Stack direction="row" spacing={2} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
            <OrganizationId id={selected.id} />
            <Chip label={`Your role: ${roleLabel(selected.role)}`} size="small" color="primary" variant="outlined" />
          </Stack>
        </Stack>
        {canInvite && capabilities.data?.invitationsEnabled === true &&
          <Button variant="contained" startIcon={<PersonAddOutlined />} onClick={() => { setSent(false); setInviteOpen(true) }}>Invite user</Button>}
      </Stack>
      {sent && <Alert severity="success">Invitation queued. If it doesn’t arrive, ask them to check spam.</Alert>}
      {roles.error && <ErrorAlert error={roles.error} />}
      <Paper variant="outlined" sx={{ overflow: 'hidden' }}>
      <Tabs value={activeTab} onChange={(_, value: 'members' | AdminSection) => setTab(value)}
        variant="scrollable" scrollButtons="auto" aria-label="Organization sections" sx={{ borderBottom: 1, borderColor: 'divider', px: 1 }}>
        <Tab value="members" label="Members" id="organization-tab-members" aria-controls="organization-panel-members" />
        {tabs.includes('invitations') && <Tab value="invitations" label="Invitations" id="organization-tab-invitations" aria-controls="organization-panel-invitations" />}
        {tabs.includes('settings') && <Tab value="settings" label="Settings" id="organization-tab-settings" aria-controls="organization-panel-settings" />}
        {tabs.includes('activity') && <Tab value="activity" label="Activity" id="organization-tab-activity" aria-controls="organization-panel-activity" />}
      </Tabs>
      {tabs.filter((item) => item !== activeTab).map((item) => (
        <Box key={item} role="tabpanel" id={`organization-panel-${item}`} aria-labelledby={`organization-tab-${item}`} hidden />
      ))}
      <Box role="tabpanel" id={`organization-panel-${activeTab}`} aria-labelledby={`organization-tab-${activeTab}`} tabIndex={0} sx={{ p: { xs: 2, sm: 3 } }}>
      {activeTab === 'members' && (
      <Box component="section" aria-labelledby="members-heading">
        <Stack spacing={0.5} sx={{ mb: 2 }}>
          <Typography id="members-heading" component="h2" variant="h5">Members</Typography>
          <Typography color="text.secondary">View and manage the people in this organization.</Typography>
        </Stack>
        <TextField label="Search members by email" value={memberSearch.input} onChange={(event) => memberSearch.setInput(event.target.value)} size="small"
          slotProps={{ htmlInput: { maxLength: 320 }, input: { startAdornment: <InputAdornment position="start"><SearchOutlined aria-hidden="true" /></InputAdornment> } }} sx={{ mb: 2, width: '100%', maxWidth: 400 }} />
        {(memberSearch.isDebouncing || users.isLoading) && <CircularProgress aria-label="Loading members" />}
        {!memberSearch.isDebouncing && users.error && <ErrorAlert error={users.error} onRetry={() => void users.refetch()} />}
        {!memberSearch.isDebouncing && users.data && (users.data.items.length === 0 ? (
          <Typography color="text.secondary">{memberSearch.search ? 'No members match your search.' : 'No members are available to display.'}</Typography>
        ) : (
          <MemberTable api={api} subject={subject} organization={selected} roles={roles.data ?? []}
            permissions={permissions} users={users.data.items} />
        ))}
        <Stack direction="row" spacing={1}>
          {!memberSearch.isDebouncing && memberSearch.hasPrevious && <Button onClick={memberSearch.previous}>Previous members</Button>}
          {!memberSearch.isDebouncing && users.data?.nextCursor && <Button onClick={() => memberSearch.next(users.data!.nextCursor!)}>Next members</Button>}
        </Stack>
      </Box>
      )}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.isLoading && <CircularProgress aria-label="Checking invitation availability" />}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.error && <Alert severity="error">Could not check whether invitations are available. Refresh the page or contact support.</Alert>}
      {(activeTab === 'members' || activeTab === 'invitations') && (canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.data?.invitationsEnabled === false && <Alert severity="info">Invitations are not available in this environment.</Alert>}
      {activeTab !== 'members' && actorRole && (
        <OrganizationAdministration api={api} subject={subject} organization={selected} roles={roles.data ?? []}
          permissions={permissions} users={users.data?.items ?? []} section={activeTab}
          invitationsEnabled={capabilities.data?.invitationsEnabled === true} ssoSetupEnabled={capabilities.data?.ssoSetup === true} />
      )}
      </Box>
      </Paper>
      {canInvite && capabilities.data?.invitationsEnabled === true && (
        <Dialog open={inviteOpen} onClose={() => { if (!invitation.isPending) setInviteOpen(false) }} aria-labelledby="invite-heading" fullWidth maxWidth="sm">
          <DialogTitle id="invite-heading">Invite a user</DialogTitle>
          <DialogContent>
          <Stack component="form" id="invite-form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
            <Typography color="text.secondary">The invitation expires in six days. They must use the email address that received it.</Typography>
            <TextField label="Email" type="email" required value={email} onChange={(event) => { setEmail(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }} />
            <TextField select label="Role" required value={selectedRole ? roleId : ''} onChange={(event) => { setRoleId(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }}>
              {assignableRoles.map((role) => <MenuItem key={role.id} value={role.id}>{roleLabel(role.code)}</MenuItem>)}
            </TextField>
            {selectedRole && <Typography variant="body2" color="text.secondary">{selectedRole.permissions.length
              ? `Permissions: ${selectedRole.permissions.map((permission) => permissionDescriptions[permission] ?? permission).join(', ')}.`
              : 'This role has no permissions.'}</Typography>}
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
