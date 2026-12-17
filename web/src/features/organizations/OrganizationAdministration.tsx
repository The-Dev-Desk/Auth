import ForwardToInboxOutlined from '@mui/icons-material/ForwardToInboxOutlined'
import { Alert, Autocomplete, Box, Button, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, Divider, MenuItem, Paper, Stack, Tab, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Tabs, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { delegableRoles } from './delegableRoles'
import { roleLabel } from './roleLabel'
import { SsoSetup } from './SsoSetup'
import { usePagedSearch } from './usePagedSearch'

type Membership = { id: string; userId: string; role: string; isActive: boolean; version: number }
type VersionedOrganization = { id: string; name: string; version: number }
type Invitation = { id: string; email: string; role: string; expiresAt: string; status: string; version: number }
type AuditRecord = { id: string; action: string; actorType: string; actorId: string; targetType: string; targetId: string; occurredAt: string; reason: string | null }
type AdminProps = { api: ApiRequest; subject: string; organization: Organization; roles: Role[]; permissions: string[]; users: TenantUser[]; invitationsEnabled: boolean; ssoSetupEnabled?: boolean }
export type AdminSection = 'invitations' | 'settings' | 'activity'
type Action = { path: string; method: 'POST' | 'PATCH' | 'DELETE'; version: number; body?: object }

const auditActionLabels: Record<string, string> = {
  'organization.created': 'Organization created',
  'organization.updated': 'Organization updated',
  'organization.archived': 'Organization archived',
  'organization.restored': 'Organization restored',
  'organization.ownership_transferred': 'Ownership transferred',
  'user.created': 'User created',
  'membership.created': 'Member added',
  'membership.removed': 'Member removed',
  'membership.role_changed': 'Member role changed',
  'invitation.created': 'Invitation created',
  'invitation.accepted': 'Invitation accepted',
  'invitation.revoked': 'Invitation revoked',
  'invitation.resent': 'Invitation resent',
  'invitation.expired': 'Invitation expired',
}

function dateInstant(date: string, nextDay: boolean): string | null {
  const value = new Date(`${date}T00:00:00`)
  if (Number.isNaN(value.getTime())) return null
  if (nextDay) value.setDate(value.getDate() + 1)
  const instant = value.toISOString()
  return /^\d{4}-/.test(instant) && !instant.startsWith('0000-') ? instant : null
}

function useMemberships(api: ApiRequest, subject: string, organizationId: string, users: TenantUser[], enabled: boolean) {
  const ids = users.map((user) => user.id).sort()
  return useQuery({
    queryKey: ['memberships', subject, organizationId, ids],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams()
      ids.forEach((id) => params.append('userId', id))
      return api<Page<Membership>>(`/memberships?${params}`, { tenantId: organizationId, signal })
    },
    enabled: enabled && ids.length > 0,
    staleTime: 15_000,
  })
}

function useAdminAction(api: ApiRequest, subject: string, organizationId: string, afterSuccess?: (action: Action) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (action: Action) => api(action.path, {
      method: action.method, tenantId: organizationId, expectedVersion: action.version, body: action.body,
    }),
    onSuccess: async (_, action) => {
      afterSuccess?.(action)
      await Promise.all(['organizations', 'organization-detail', 'users', 'memberships', 'invitations', 'audit'].map(
        (key) => queryClient.invalidateQueries({ queryKey: [key, subject] }),
      ))
    },
  })
}

function ConfirmAction({ title, description, label, buttonText, confirmLabel, disabled, confirmationText, onConfirm }: {
  title: string; description: string; label: string; buttonText?: string; confirmLabel: string; disabled?: boolean; confirmationText?: string; onConfirm: () => void
}) {
  const [open, setOpen] = useState(false)
  const [confirmation, setConfirmation] = useState('')
  return (
    <>
      <Button color="error" aria-label={label} disabled={disabled} onClick={() => { setConfirmation(''); setOpen(true) }}>{buttonText ?? label}</Button>
      <Dialog open={open} onClose={() => setOpen(false)} aria-labelledby="confirm-title" aria-describedby="confirm-description">
        <DialogTitle id="confirm-title">{title}</DialogTitle>
        <DialogContent>
          <DialogContentText id="confirm-description">{description}</DialogContentText>
          {confirmationText && <TextField autoFocus fullWidth margin="normal" label="Type the organization name to confirm"
            value={confirmation} onChange={(event) => setConfirmation(event.target.value)} />}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setOpen(false)}>Cancel</Button>
          <Button color="error" variant="contained" disabled={confirmationText !== undefined && confirmation !== confirmationText}
            onClick={() => { setOpen(false); onConfirm() }}>{confirmLabel}</Button>
        </DialogActions>
      </Dialog>
    </>
  )
}

function ActionResult({ error, success }: { error: unknown; success: boolean }) {
  return <>{error && <ErrorAlert error={error} />}{success && <Alert severity="success">Changes saved.</Alert>}</>
}

export function OrganizationAdministration(props: AdminProps & { section: AdminSection }) {
  const { api, subject, organization, permissions, invitationsEnabled, section } = props
  const can = (permission: string) => permissions.includes(permission)
  return (
    <>
      {section === 'settings' && can('organization.write') && <OrganizationSettings {...props} />}
      {section === 'invitations' && can('invitation.read') && invitationsEnabled && <InvitationManagement api={api} subject={subject} organizationId={organization.id} canRevoke={can('invitation.write')} />}
      {section === 'activity' && can('audit.read') && <AuditHistory api={api} subject={subject} organizationId={organization.id} />}
    </>
  )
}

export function MemberTable({ api, subject, organization, roles, permissions, users }: Omit<AdminProps, 'invitationsEnabled'>) {
  const canReadMemberships = permissions.includes('membership.read')
  const canManage = canReadMemberships && (permissions.includes('membership.write') || permissions.includes('user.delete'))
  const memberships = useMemberships(api, subject, organization.id, users, canReadMemberships)
  const assignableRoles = delegableRoles(roles, permissions)
  return (
    <>
      {memberships.isLoading && canReadMemberships && <CircularProgress aria-label="Loading memberships" size={24} />}
      {memberships.error && <ErrorAlert error={memberships.error} onRetry={() => void memberships.refetch()} />}
      <TableContainer component={Paper} variant="outlined">
        <Table aria-label="Organization members" size="small" sx={{ display: { xs: 'block', sm: 'table' } }}>
          <TableHead sx={{ position: { xs: 'absolute', sm: 'static' }, width: { xs: '1px', sm: 'auto' }, height: { xs: '1px', sm: 'auto' },
            overflow: { xs: 'hidden', sm: 'visible' }, clipPath: { xs: 'inset(50%)', sm: 'none' } }}>
            <TableRow>
              <TableCell scope="col">Email</TableCell>
              <TableCell scope="col">Status</TableCell>
              {canReadMemberships && <TableCell scope="col">Role</TableCell>}
              {canManage && <TableCell scope="col">Actions</TableCell>}
            </TableRow>
          </TableHead>
          <TableBody sx={{ display: { xs: 'block', sm: 'table-row-group' } }}>
            {users.map((user) => (
              <MemberRow key={user.id} api={api} subject={subject} organizationId={organization.id} user={user}
                membership={memberships.data?.items.find((item) => item.userId === user.id)}
                roles={assignableRoles} showRole={canReadMemberships} showActions={canManage}
                canChangeRole={permissions.includes('membership.write')} canRemove={permissions.includes('user.delete')} />
            ))}
          </TableBody>
        </Table>
      </TableContainer>
    </>
  )
}

function OrganizationSettings({ api, subject, organization, permissions, ssoSetupEnabled }: AdminProps) {
  const navigate = useNavigate()
  const [name, setName] = useState(organization.name)
  const [nameVersion, setNameVersion] = useState<number | null>(null)
  const [newOwner, setNewOwner] = useState<TenantUser | null>(null)
  const ownerSearch = usePagedSearch()
  const [reason, setReason] = useState('')
  const [transferVersion, setTransferVersion] = useState<number | null>(null)
  const detail = useQuery({
    queryKey: ['organization-detail', subject, organization.id],
    queryFn: () => api<VersionedOrganization>(`/organizations/${organization.id}`, { tenantId: organization.id }),
  })
  const ownerCandidates = useQuery({
    queryKey: ['users', subject, organization.id, 'owner-candidates', ownerSearch.search, ownerSearch.cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'email', search: ownerSearch.search })
      if (ownerSearch.cursor) params.set('cursor', ownerSearch.cursor)
      return api<Page<TenantUser>>(`/users?${params}`, { tenantId: organization.id, signal })
    },
    enabled: organization.role === 'Owner' && transferVersion !== null && !ownerSearch.isDebouncing,
    staleTime: 15_000,
  })
  const candidateMemberships = useMemberships(api, subject, organization.id, ownerCandidates.data?.items ?? [],
    organization.role === 'Owner' && transferVersion !== null && !ownerSearch.isDebouncing && permissions.includes('membership.read'))
  const action = useAdminAction(api, subject, organization.id, (completed) => {
    if (completed.path === `/organizations/${organization.id}/archive`) navigate('/')
  })
  const submitName = (event: FormEvent) => {
    event.preventDefault()
    if (nameVersion !== null) action.mutate(
      { path: `/organizations/${organization.id}`, method: 'PATCH', version: nameVersion, body: { name: name.trim() } },
      { onSuccess: () => setNameVersion(null) },
    )
  }
  const candidates = (ownerCandidates.data?.items ?? []).filter((user) => user.status === 'active' && candidateMemberships.data?.items.some((member) => member.userId === user.id && member.isActive && member.role !== 'Owner'))
  if (newOwner && !candidates.some((user) => user.id === newOwner.id)) candidates.push(newOwner)
  return (
    <Box component="section" aria-labelledby="settings-heading">
      <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
        <Typography id="settings-heading" component="h2" variant="h5">Organization settings</Typography>
        <Typography color="text.secondary">Update your organization details and manage ownership.</Typography>
        {detail.isLoading && <CircularProgress aria-label="Loading organization settings" />}
        {detail.error && <ErrorAlert error={detail.error} />}
        {detail.data && (
          <>
            <Stack component="form" onSubmit={submitName} spacing={1} sx={{ width: '100%', maxWidth: 400 }}>
              <TextField label="Organization name" required value={nameVersion === null ? detail.data.name : name} onChange={(event) => {
                if (nameVersion === null) setNameVersion(detail.data.version)
                setName(event.target.value)
              }} slotProps={{ htmlInput: { maxLength: 200 } }} />
              <Button type="submit" variant="contained" sx={{ alignSelf: 'flex-start' }} disabled={action.isPending || !name.trim() || nameVersion === null}>Save organization name</Button>
            </Stack>
            {ssoSetupEnabled && <SsoSetup api={api} subject={subject} organizationId={organization.id} />}
            {organization.role === 'Owner' && (
              <>
                <Divider flexItem />
                <Box>
                  <Typography component="h3" variant="subtitle1" sx={{ fontWeight: 600 }}>Ownership</Typography>
                  <Typography variant="body2" color="text.secondary">Choose another member to manage this organization.</Typography>
                </Box>
                <Button color="primary" disabled={action.isPending} onClick={() => {
                  action.reset()
                  setNewOwner(null); setReason(''); ownerSearch.reset()
                  setTransferVersion(detail.data.version)
                }}>Transfer ownership</Button>
                <Dialog open={transferVersion !== null} onClose={() => { if (!action.isPending) setTransferVersion(null) }}
                  aria-labelledby="transfer-ownership-title" aria-describedby="transfer-ownership-description" fullWidth maxWidth="sm">
                  <DialogTitle id="transfer-ownership-title">Transfer ownership</DialogTitle>
                  <DialogContent>
                    <Stack spacing={2} sx={{ pt: 1 }}>
                      <DialogContentText id="transfer-ownership-description">The selected member becomes the owner and your role becomes Admin.</DialogContentText>
                      <Autocomplete
                        disablePortal openOnFocus options={ownerSearch.isDebouncing || ownerCandidates.error || candidateMemberships.error ? (newOwner ? [newOwner] : []) : candidates} value={newOwner}
                        inputValue={newOwner?.email ?? ownerSearch.input} filterOptions={(options) => options}
                        getOptionLabel={(user) => user.email} isOptionEqualToValue={(option, value) => option.id === value.id}
                        loading={ownerSearch.isDebouncing || ownerCandidates.isLoading || candidateMemberships.isLoading}
                        noOptionsText={ownerCandidates.error || candidateMemberships.error ? 'Could not load members.' : 'No eligible members found on this page.'}
                        onChange={(_, value) => { setNewOwner(value); if (!value) ownerSearch.setInput('') }}
                        onInputChange={(_, value, reason) => { if (reason === 'input') { setNewOwner(null); ownerSearch.setInput(value) } }}
                        renderInput={(params) => <TextField {...params} size="small" label="Find a new owner by email" required
                          slotProps={{ ...params.slotProps, htmlInput: { ...params.slotProps.htmlInput, maxLength: 320 } }} />}
                        fullWidth
                      />
                      {!ownerSearch.isDebouncing && ownerCandidates.error && <ErrorAlert error={ownerCandidates.error} onRetry={() => void ownerCandidates.refetch()} />}
                      {!ownerSearch.isDebouncing && candidateMemberships.error && <ErrorAlert error={candidateMemberships.error} onRetry={() => void candidateMemberships.refetch()} />}
                      {!ownerSearch.isDebouncing && (ownerSearch.hasPrevious || ownerCandidates.data?.nextCursor) && <Stack direction="row" spacing={1}>
                        {ownerSearch.hasPrevious && <Button onClick={ownerSearch.previous}>Previous owner candidates</Button>}
                        {ownerCandidates.data?.nextCursor && <Button onClick={() => ownerSearch.next(ownerCandidates.data!.nextCursor!)}>Next owner candidates</Button>}
                      </Stack>}
                      <TextField label="Transfer reason" required value={reason} onChange={(event) => setReason(event.target.value)} slotProps={{ htmlInput: { maxLength: 1000 } }} fullWidth />
                      {action.error && <ErrorAlert error={action.error} />}
                    </Stack>
                  </DialogContent>
                  <DialogActions>
                    <Button disabled={action.isPending} onClick={() => setTransferVersion(null)}>Cancel</Button>
                    <Button variant="contained" disabled={action.isPending || !newOwner || !reason.trim() || transferVersion === null || Boolean(ownerCandidates.error || candidateMemberships.error)}
                      onClick={() => {
                        if (newOwner && transferVersion !== null) action.mutate(
                          { path: `/organizations/${organization.id}/ownership-transfers`, method: 'POST', version: transferVersion, body: { newOwnerUserId: newOwner.id, reason: reason.trim() } },
                          { onSuccess: () => setTransferVersion(null) },
                        )
                      }}>Transfer ownership</Button>
                  </DialogActions>
                </Dialog>
              </>
            )}
            {organization.role === 'Owner' && <>
              <Divider flexItem />
              <Box>
                <Typography component="h3" variant="subtitle1" sx={{ fontWeight: 600 }}>Archive organization</Typography>
                <Typography variant="body2" color="text.secondary">Disable access while keeping the organization available for recovery.</Typography>
              </Box>
              <ConfirmAction title="Archive organization?" description="Archiving disables access for all members. You can restore the organization while it remains archived. If automatic deletion is enabled, it becomes eligible for permanent deletion after 30 days."
                label="Archive organization" confirmLabel="Archive organization" disabled={action.isPending} confirmationText={detail.data.name}
                onConfirm={() => action.mutate({ path: `/organizations/${organization.id}/archive`, method: 'POST', version: detail.data.version })} />
            </>}
          </>
        )}
        {transferVersion === null && <ActionResult error={action.error} success={action.isSuccess} />}
      </Stack>
    </Box>
  )
}

function MemberRow({ api, subject, organizationId, user, membership, roles, showRole, showActions, canChangeRole, canRemove }: {
  api: ApiRequest; subject: string; organizationId: string; user: TenantUser; membership?: Membership; roles: Role[]
  showRole: boolean; showActions: boolean; canChangeRole: boolean; canRemove: boolean
}) {
  const [roleChange, setRoleChange] = useState<{ code: string; version: number } | null>(null)
  const action = useAdminAction(api, subject, organizationId)
  return (
    <TableRow sx={{ display: { xs: 'block', sm: 'table-row' }, borderBottom: { xs: 1, sm: 0 }, borderBottomColor: { xs: 'divider', sm: 'divider' }, '&:last-child': { borderBottom: 0 },
      '& > .MuiTableCell-root': { borderBottom: { xs: 0, sm: 1 }, borderBottomColor: { xs: 'divider', sm: 'divider' }, display: { xs: 'block', sm: 'table-cell' }, px: 2, py: { xs: 0.75, sm: 1 } },
      '& > .MuiTableCell-root:first-of-type': { pt: { xs: 2, sm: 1 } }, '& > .MuiTableCell-root:last-child': { pb: { xs: 2, sm: 1 } } }}>
      <TableCell component="th" scope="row" sx={{ overflowWrap: 'anywhere', fontWeight: 600 }}>{user.email}</TableCell>
      <TableCell><Chip size="small" label={user.status === 'active' ? 'Active' : user.status} variant="outlined" /></TableCell>
      {showRole && <TableCell><Box component="span" sx={{ display: { xs: 'inline', sm: 'none' }, color: 'text.secondary' }}>Role: </Box>{membership ? roleLabel(membership.role) : '—'}</TableCell>}
      {showActions && <TableCell>
        <Stack direction="row" sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
        {membership?.isActive && membership.role !== 'Owner' && canChangeRole && (
          <Button aria-label={`Edit role for ${user.email}`} disabled={action.isPending}
            onClick={() => { action.reset(); setRoleChange({ code: membership.role, version: membership.version }) }}>Edit role</Button>
        )}
        {membership?.isActive && membership.role !== 'Owner' && canRemove && (
          <ConfirmAction title="Remove member?" description={`Remove ${user.email} from this organization? Their account and other memberships are not deleted.`}
            label={`Remove ${user.email}`} buttonText="Remove" confirmLabel="Remove member" disabled={action.isPending}
            onConfirm={() => action.mutate({ path: `/memberships/${membership.id}`, method: 'DELETE', version: membership.version })} />
        )}
        </Stack>
        {roleChange === null && <ActionResult error={action.error} success={action.isSuccess} />}
        {membership && <Dialog open={roleChange !== null} onClose={() => setRoleChange(null)} aria-labelledby={`edit-role-${user.id}`} fullWidth maxWidth="xs">
          <DialogTitle id={`edit-role-${user.id}`}>Edit member role</DialogTitle>
          <DialogContent>
            <Typography color="text.secondary" sx={{ mb: 2 }}>{user.email}</Typography>
            <TextField select fullWidth label={`Role for ${user.email}`} value={roleChange?.code ?? ''}
              onChange={(event) => setRoleChange((previous) => previous && { ...previous, code: event.target.value })}>
              {roleChange && !roles.some((role) => role.code === roleChange.code) && <MenuItem value={roleChange.code} disabled>{roleLabel(roleChange.code)}</MenuItem>}
              {roles.map((role) => <MenuItem key={role.id} value={role.code}>{roleLabel(role.code)}</MenuItem>)}
            </TextField>
            {action.error && <ErrorAlert error={action.error} />}
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setRoleChange(null)}>Cancel</Button>
            <Button disabled={action.isPending || !canChangeRole || !membership.isActive || membership.role === 'Owner' || !roleChange || roleChange.code === membership.role || !roles.some((role) => role.code === roleChange.code)}
              onClick={() => roleChange && action.mutate(
                { path: `/memberships/${membership.id}`, method: 'PATCH', version: roleChange.version, body: { roleCode: roleChange.code } },
                { onSuccess: () => setRoleChange(null) },
              )}>Change role</Button>
          </DialogActions>
        </Dialog>}
      </TableCell>}
    </TableRow>
  )
}

function InvitationManagement({ api, subject, organizationId, canRevoke }: { api: ApiRequest; subject: string; organizationId: string; canRevoke: boolean }) {
  const [view, setView] = useState<'pending' | 'history'>('pending')
  const [status, setStatus] = useState('')
  const search = usePagedSearch()
  const [resendTarget, setResendTarget] = useState<Invitation | null>(null)
  const invitations = useQuery({
    queryKey: ['invitations', subject, organizationId, view, search.search, status, search.cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', view })
      if (search.search) params.set('email', search.search)
      if (view === 'history' && status) params.set('status', status)
      if (search.cursor) params.set('cursor', search.cursor)
      return api<Page<Invitation>>(`/invitations?${params}`, { tenantId: organizationId, signal })
    },
    enabled: !search.isDebouncing,
    staleTime: 15_000,
  })
  const action = useAdminAction(api, subject, organizationId)
  const queryClient = useQueryClient()
  const resend = useMutation({
    mutationFn: async (invitation: Invitation) => {
      const pending = pendingRequest(`invitation-resend.${subject}.${organizationId}`, JSON.stringify([invitation.id, invitation.version]), () => ({}))
      await api(`/invitations/${invitation.id}/resend`, {
        method: 'POST', tenantId: organizationId, expectedVersion: invitation.version, idempotencyKey: pending.key,
      })
      sessionStorage.removeItem(pending.storageKey)
    },
    onSuccess: async () => {
      setResendTarget(null)
      await Promise.all(['invitations', 'audit'].map((key) => queryClient.invalidateQueries({ queryKey: [key, subject, organizationId] })))
    },
  })
  return (
    <Box component="section" aria-labelledby="invitations-heading">
      <Typography id="invitations-heading" component="h2" variant="h5">Invitations</Typography>
      <Typography color="text.secondary" sx={{ mt: 0.5 }}>Track invitations and manage pending requests.</Typography>
      <Tabs value={view} onChange={(_, value: 'pending' | 'history') => { setView(value); setStatus(''); search.resetPage() }} aria-label="Invitation view" sx={{ mt: 1, borderBottom: 1, borderColor: 'divider' }}>
        <Tab id="invitations-pending-tab" aria-controls="invitations-panel" value="pending" label="Pending" />
        <Tab id="invitations-history-tab" aria-controls="invitations-panel" value="history" label="History" />
      </Tabs>
      <Box role="tabpanel" id="invitations-panel" aria-labelledby={`invitations-${view}-tab`} tabIndex={0} sx={{ pt: 2 }}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ mb: 2 }}>
        <TextField label="Search invitations by email" size="small" value={search.input}
          onChange={(event) => search.setInput(event.target.value)} slotProps={{ htmlInput: { maxLength: 320 } }} fullWidth />
        {view === 'history' && <TextField select label="Invitation status" size="small" value={status}
          onChange={(event) => { setStatus(event.target.value); search.resetPage() }} sx={{ minWidth: { sm: 180 } }} fullWidth>
          <MenuItem value="">All statuses</MenuItem>
          <MenuItem value="accepted">Accepted</MenuItem>
          <MenuItem value="revoked">Revoked</MenuItem>
          <MenuItem value="expired">Expired</MenuItem>
        </TextField>}
      </Stack>
      {(search.isDebouncing || invitations.isLoading) && <CircularProgress aria-label="Loading invitations" />}
      {!search.isDebouncing && invitations.error && <ErrorAlert error={invitations.error} onRetry={() => void invitations.refetch()} />}
      {!search.isDebouncing && invitations.data?.items.length === 0 && <Typography color="text.secondary">
        {search.search || status ? 'No invitations match your filters.' : view === 'pending' ? 'No pending invitations.' : 'No invitation history.'}
      </Typography>}
      <Stack spacing={1}>
        {!search.isDebouncing && invitations.data?.items.map((invitation) => (
          <Paper key={invitation.id} variant="outlined" sx={{ p: 2 }}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ justifyContent: 'space-between', alignItems: { xs: 'flex-start', sm: 'center' } }}>
              <Typography sx={{ fontWeight: 600, overflowWrap: 'anywhere', minWidth: 0 }}>{invitation.email}</Typography>
              <Chip size="small" variant="outlined" label={invitation.status.replace(/^./, (letter) => letter.toUpperCase())} />
            </Stack>
            <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
              Role: {roleLabel(invitation.role)}
              {invitation.status === 'pending' && ` · Expires: ${new Date(invitation.expiresAt).toLocaleString()}`}
              {invitation.status === 'expired' && ` · Expired: ${new Date(invitation.expiresAt).toLocaleString()}`}
            </Typography>
            {canRevoke && invitation.status === 'pending' && (
              <>
              <Button startIcon={<ForwardToInboxOutlined />} aria-label={`Resend ${invitation.email}`} disabled={resend.isPending} onClick={() => { resend.reset(); setResendTarget(invitation) }}>Resend</Button>
              <ConfirmAction title="Revoke invitation?" description={`The invitation for ${invitation.email} will no longer be usable.`}
                label={`Revoke ${invitation.email}`} buttonText="Revoke" confirmLabel="Revoke invitation" disabled={action.isPending}
                onConfirm={() => action.mutate({ path: `/invitations/${invitation.id}/revoke`, method: 'POST', version: invitation.version })} />
              </>
            )}
          </Paper>
        ))}
      </Stack>
      {!search.isDebouncing && search.hasPrevious && <Button onClick={search.previous}>Previous invitations</Button>}
      {!search.isDebouncing && invitations.data?.nextCursor && <Button onClick={() => search.next(invitations.data!.nextCursor!)}>Next invitations</Button>}
      </Box>
      <ActionResult error={action.error} success={action.isSuccess} />
      {resend.isSuccess && <Alert severity="success">Replacement invitation queued. Email delivery is not guaranteed.</Alert>}
      <Dialog open={resendTarget !== null} onClose={() => { if (!resend.isPending) setResendTarget(null) }} aria-labelledby="resend-title" aria-describedby="resend-description">
        <DialogTitle id="resend-title">Resend invitation?</DialogTitle>
        <DialogContent>
          <DialogContentText id="resend-description">
            A replacement invitation for {resendTarget?.email} will be queued for email delivery, which is not guaranteed. The previous link will stop working and the new link expires in six days.
          </DialogContentText>
          {resend.error && <>
            {resend.error instanceof ApiError && resend.error.problemType?.endsWith(':invitation-resend-rate-limited') &&
              <Typography color="text.secondary">This invitation was resent recently.</Typography>}
            <ErrorAlert error={resend.error} />
          </>}
        </DialogContent>
        <DialogActions>
          <Button disabled={resend.isPending} onClick={() => setResendTarget(null)}>Cancel</Button>
          <Button variant="contained" disabled={resend.isPending} onClick={() => resendTarget && resend.mutate(resendTarget)}>
            {resend.isPending ? 'Queuing…' : 'Resend invitation'}
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}

function AuditHistory({ api, subject, organizationId }: { api: ApiRequest; subject: string; organizationId: string }) {
  const [action, setAction] = useState('')
  const [fromDate, setFromDate] = useState('')
  const [toDate, setToDate] = useState('')
  const [cursors, setCursors] = useState<(string | null)[]>([null])
  const cursor = cursors[cursors.length - 1]
  const from = fromDate ? dateInstant(fromDate, false) : null
  const until = toDate ? dateInstant(toDate, true) : null
  const invalidDates = Boolean((fromDate && !from) || (toDate && !until) || (fromDate && toDate && fromDate > toDate))
  const audit = useQuery({
    queryKey: ['audit', subject, organizationId, action, from, until, cursor],
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'recent' })
      if (action) params.set('action', action)
      if (from) params.set('from', from)
      if (until) params.set('until', until)
      if (cursor) params.set('cursor', cursor)
      return api<Page<AuditRecord>>(`/audit-records?${params}`, { tenantId: organizationId, signal })
    },
    enabled: !invalidDates,
    staleTime: 15_000,
  })
  return (
    <Box component="section" aria-labelledby="audit-heading">
      <Typography id="audit-heading" component="h2" variant="h5">Audit history</Typography>
      <Typography color="text.secondary" sx={{ mt: 0.5, mb: 2 }}>Review recorded changes to this organization.</Typography>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ mb: 1 }}>
        <TextField select label="Event type" size="small" value={action} fullWidth
          onChange={(event) => { setAction(event.target.value); setCursors([null]) }}>
          <MenuItem value="">All events</MenuItem>
          {Object.entries(auditActionLabels).map(([code, label]) => <MenuItem key={code} value={code}>{label}</MenuItem>)}
        </TextField>
        <TextField label="From date" type="date" size="small" value={fromDate} fullWidth
          onChange={(event) => { setFromDate(event.target.value); setCursors([null]) }}
          slotProps={{ inputLabel: { shrink: true } }} />
        <TextField label="To date" type="date" size="small" value={toDate} fullWidth
          onChange={(event) => { setToDate(event.target.value); setCursors([null]) }}
          slotProps={{ inputLabel: { shrink: true } }} />
      </Stack>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>Dates use your local time.</Typography>
      {invalidDates && <Alert severity="error">Enter valid dates with the start on or before the end.</Alert>}
      {!invalidDates && audit.isLoading && <CircularProgress aria-label="Loading audit history" />}
      {!invalidDates && audit.error && <ErrorAlert error={audit.error} onRetry={() => void audit.refetch()} />}
      {!invalidDates && audit.data?.items.length === 0 && <Typography color="text.secondary">
        {action || fromDate || toDate ? 'No activity matches your filters.' : 'No audit records.'}
      </Typography>}
      <Stack component="ul" spacing={1} sx={{ listStyle: 'none', p: 0, m: 0 }}>
        {!invalidDates && audit.data?.items.map((record) => (
          <Paper component="li" key={record.id} variant="outlined" sx={{ p: 2, minWidth: 0 }}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={0.5} sx={{ justifyContent: 'space-between', alignItems: { sm: 'baseline' } }}>
              <Typography sx={{ fontWeight: 600 }}>{auditActionLabels[record.action] ?? record.action}</Typography>
              <Typography component="time" dateTime={record.occurredAt} variant="body2" color="text.secondary">{new Date(record.occurredAt).toLocaleString()}</Typography>
            </Stack>
            {record.reason && <Typography variant="body2" sx={{ mt: 0.5, overflowWrap: 'anywhere' }}>Reason: {record.reason}</Typography>}
            <Box component="details" sx={{ mt: 0.5 }}>
              <Typography component="summary" variant="body2" color="text.secondary" sx={{ cursor: 'pointer' }}>Technical details</Typography>
              <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5, overflowWrap: 'anywhere' }}>
                {record.action} · {record.actorType}: {record.actorId} · {record.targetType}: {record.targetId}
              </Typography>
            </Box>
          </Paper>
        ))}
      </Stack>
      {!invalidDates && cursors.length > 1 && <Button onClick={() => setCursors((previous) => previous.slice(0, -1))}>Previous activity</Button>}
      {!invalidDates && audit.data?.nextCursor && <Button onClick={() => setCursors((previous) => [...previous, audit.data!.nextCursor])}>Next activity</Button>}
    </Box>
  )
}
