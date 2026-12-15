import ForwardToInboxOutlined from '@mui/icons-material/ForwardToInboxOutlined'
import { Alert, Box, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, MenuItem, Paper, Stack, Tab, Tabs, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { delegableRoles } from './delegableRoles'

type Membership = { id: string; userId: string; role: string; isActive: boolean; version: number }
type VersionedOrganization = { id: string; name: string; version: number }
type Invitation = { id: string; email: string; role: string; expiresAt: string; status: string; version: number }
type AuditRecord = { id: string; action: string; actorType: string; actorId: string; targetType: string; targetId: string; occurredAt: string; reason: string | null }
type AdminProps = { api: ApiRequest; subject: string; organization: Organization; roles: Role[]; permissions: string[]; users: TenantUser[]; invitationsEnabled: boolean }
type Action = { path: string; method: 'POST' | 'PATCH' | 'DELETE'; version: number; body?: object }

function useMemberships(api: ApiRequest, subject: string, organizationId: string, users: TenantUser[], enabled: boolean) {
  const ids = users.map((user) => user.id).sort()
  return useQuery({
    queryKey: ['memberships', subject, organizationId, ids],
    queryFn: () => {
      const params = new URLSearchParams()
      ids.forEach((id) => params.append('userId', id))
      return api<Page<Membership>>(`/memberships?${params}`, { tenantId: organizationId })
    },
    enabled: enabled && ids.length > 0,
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

function ConfirmAction({ title, description, label, disabled, confirmationText, onConfirm }: {
  title: string; description: string; label: string; disabled?: boolean; confirmationText?: string; onConfirm: () => void
}) {
  const [open, setOpen] = useState(false)
  const [confirmation, setConfirmation] = useState('')
  return (
    <>
      <Button color="error" disabled={disabled} onClick={() => { setConfirmation(''); setOpen(true) }}>{label}</Button>
      <Dialog open={open} onClose={() => setOpen(false)} aria-labelledby="confirm-title" aria-describedby="confirm-description">
        <DialogTitle id="confirm-title">{title}</DialogTitle>
        <DialogContent>
          <DialogContentText id="confirm-description">{description}</DialogContentText>
          {confirmationText && <TextField autoFocus fullWidth margin="normal" label="Type the organization name to confirm"
            value={confirmation} onChange={(event) => setConfirmation(event.target.value)} />}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setOpen(false)}>Cancel</Button>
          <Button color="error" disabled={confirmationText !== undefined && confirmation !== confirmationText}
            onClick={() => { setOpen(false); onConfirm() }}>Confirm</Button>
        </DialogActions>
      </Dialog>
    </>
  )
}

function ActionResult({ error, success }: { error: unknown; success: boolean }) {
  return <>{error && <ErrorAlert error={error} />}{success && <Alert severity="success">Changes saved.</Alert>}</>
}

export function OrganizationAdministration(props: AdminProps) {
  const { api, subject, organization, roles, permissions, users, invitationsEnabled } = props
  const can = (permission: string) => permissions.includes(permission)
  const canManageMembers = can('membership.read') && (can('membership.write') || can('user.delete') || (organization.role === 'Owner' && can('organization.write')))
  const assignableRoles = delegableRoles(roles, permissions)
  const memberships = useMemberships(api, subject, organization.id, users, canManageMembers)
  return (
    <>
      {can('organization.write') && <OrganizationSettings {...props} />}
      {canManageMembers && (
        <Box component="section" aria-labelledby="manage-members-heading">
          <Typography id="manage-members-heading" component="h2" variant="h5" sx={{ mb: 2 }}>Manage members</Typography>
          {memberships.isLoading && canManageMembers && <CircularProgress aria-label="Loading memberships" />}
          {memberships.error && <ErrorAlert error={memberships.error} />}
          <Stack spacing={2}>
            {users.map((user) => (
              <MemberControls key={user.id} api={api} subject={subject} organizationId={organization.id} user={user}
                membership={memberships.data?.items.find((item) => item.userId === user.id)}
                roles={assignableRoles}
                canChangeRole={can('membership.write')} canRemove={can('user.delete')} />
            ))}
          </Stack>
        </Box>
      )}
      {can('invitation.read') && invitationsEnabled && <InvitationManagement api={api} subject={subject} organizationId={organization.id} canRevoke={can('invitation.write')} />}
      {can('audit.read') && <AuditHistory api={api} subject={subject} organizationId={organization.id} />}
    </>
  )
}

function OrganizationSettings({ api, subject, organization, permissions }: AdminProps) {
  const navigate = useNavigate()
  const [name, setName] = useState(organization.name)
  const [nameVersion, setNameVersion] = useState<number | null>(null)
  const [newOwner, setNewOwner] = useState<TenantUser | null>(null)
  const [ownerSearchInput, setOwnerSearchInput] = useState('')
  const [ownerSearch, setOwnerSearch] = useState('')
  const [ownerCursors, setOwnerCursors] = useState<(string | null)[]>([null])
  const ownerCursor = ownerCursors[ownerCursors.length - 1]
  const [reason, setReason] = useState('')
  const detail = useQuery({
    queryKey: ['organization-detail', subject, organization.id],
    queryFn: () => api<VersionedOrganization>(`/organizations/${organization.id}`, { tenantId: organization.id }),
  })
  const ownerCandidates = useQuery({
    queryKey: ['users', subject, organization.id, 'owner-candidates', ownerSearch, ownerCursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'email', search: ownerSearch })
      if (ownerCursor) params.set('cursor', ownerCursor)
      return api<Page<TenantUser>>(`/users?${params}`, { tenantId: organization.id })
    },
    enabled: organization.role === 'Owner',
  })
  const candidateMemberships = useMemberships(api, subject, organization.id, ownerCandidates.data?.items ?? [],
    organization.role === 'Owner' && permissions.includes('membership.read'))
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
    <Paper component="section" aria-labelledby="settings-heading" variant="outlined" sx={{ p: 2 }}>
      <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
        <Typography id="settings-heading" component="h2" variant="h5">Organization settings</Typography>
        {detail.isLoading && <CircularProgress aria-label="Loading organization settings" />}
        {detail.error && <ErrorAlert error={detail.error} />}
        {detail.data && (
          <>
            <Stack component="form" onSubmit={submitName} spacing={1} sx={{ width: '100%', maxWidth: 400 }}>
              <TextField label="Organization name" required value={nameVersion === null ? detail.data.name : name} onChange={(event) => {
                if (nameVersion === null) setNameVersion(detail.data.version)
                setName(event.target.value)
              }} slotProps={{ htmlInput: { maxLength: 200 } }} />
              <Button type="submit" disabled={action.isPending || !name.trim() || nameVersion === null}>Save organization name</Button>
            </Stack>
            {organization.role === 'Owner' && (
              <>
                <Typography component="h3" variant="h6">Transfer ownership</Typography>
                <Stack component="form" direction="row" spacing={1} onSubmit={(event) => {
                  event.preventDefault()
                  setOwnerCursors([null])
                  setOwnerSearch(ownerSearchInput.trim())
                }}>
                  <TextField size="small" label="Find a new owner by email" value={ownerSearchInput}
                    onChange={(event) => setOwnerSearchInput(event.target.value)} slotProps={{ htmlInput: { maxLength: 320 } }} />
                  <Button type="submit">Search</Button>
                </Stack>
                {ownerCandidates.error && <ErrorAlert error={ownerCandidates.error} />}
                {candidateMemberships.error && <ErrorAlert error={candidateMemberships.error} />}
                {ownerCandidates.isLoading && <CircularProgress aria-label="Loading owner candidates" size={20} />}
                {candidateMemberships.isLoading && <CircularProgress aria-label="Loading candidate memberships" size={20} />}
                <TextField select label="New owner" value={newOwner?.id ?? ''} onChange={(event) => setNewOwner(candidates.find((user) => user.id === event.target.value) ?? null)} sx={{ width: '100%', maxWidth: 400 }}>
                  {candidates.map((user) => <MenuItem key={user.id} value={user.id}>{user.email}</MenuItem>)}
                </TextField>
                <Stack direction="row" spacing={1}>
                  {ownerCursors.length > 1 && <Button onClick={() => setOwnerCursors((previous) => previous.slice(0, -1))}>Previous owner candidates</Button>}
                  {ownerCandidates.data?.nextCursor && <Button onClick={() => setOwnerCursors((previous) => [...previous, ownerCandidates.data!.nextCursor])}>Next owner candidates</Button>}
                </Stack>
                <TextField label="Transfer reason" value={reason} onChange={(event) => setReason(event.target.value)} slotProps={{ htmlInput: { maxLength: 1000 } }} sx={{ width: '100%', maxWidth: 400 }} />
                <ConfirmAction title="Transfer ownership?" description={`${newOwner?.email ?? 'The selected member'} becomes the owner and your role becomes Admin.`}
                  label="Transfer ownership" disabled={action.isPending || !newOwner || !reason.trim()}
                  onConfirm={() => action.mutate({ path: `/organizations/${organization.id}/ownership-transfers`, method: 'POST', version: detail.data.version, body: { newOwnerUserId: newOwner!.id, reason: reason.trim() } })} />
              </>
            )}
            {organization.role === 'Owner' && <ConfirmAction title="Archive organization?" description="Archiving disables access for all members. You can restore the organization while it remains archived. If automatic deletion is enabled, it becomes eligible for permanent deletion after 30 days."
              label="Archive organization" disabled={action.isPending} confirmationText={detail.data.name}
              onConfirm={() => action.mutate({ path: `/organizations/${organization.id}/archive`, method: 'POST', version: detail.data.version })} />}
          </>
        )}
        <ActionResult error={action.error} success={action.isSuccess} />
      </Stack>
    </Paper>
  )
}

function MemberControls({ api, subject, organizationId, user, membership, roles, canChangeRole, canRemove }: {
  api: ApiRequest; subject: string; organizationId: string; user: TenantUser; membership?: Membership; roles: Role[]
  canChangeRole: boolean; canRemove: boolean
}) {
  const [roleChange, setRoleChange] = useState<{ code: string; version: number } | null>(null)
  const action = useAdminAction(api, subject, organizationId)
  return (
    <Paper variant="outlined" sx={{ p: 2 }}>
      <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
        <Typography component="h3" variant="subtitle1">{user.email}</Typography>
        {membership && <Typography variant="body2">Role: {membership.role}</Typography>}
        {membership && membership.role !== 'Owner' && canChangeRole && (
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
            <TextField select size="small" label={`Role for ${user.email}`} value={roleChange?.code ?? ''}
              onChange={(event) => setRoleChange({ code: event.target.value, version: membership.version })} sx={{ minWidth: 160 }}>
              {roles.map((role) => <MenuItem key={role.id} value={role.code}>{role.code}</MenuItem>)}
            </TextField>
            <Button disabled={action.isPending || !roleChange || roleChange.code === membership.role}
              onClick={() => roleChange && action.mutate(
                { path: `/memberships/${membership.id}`, method: 'PATCH', version: roleChange.version, body: { roleCode: roleChange.code } },
                { onSuccess: () => setRoleChange(null) },
              )}>Change role</Button>
          </Stack>
        )}
        {membership && membership.role !== 'Owner' && canRemove && (
          <ConfirmAction title="Remove member?" description={`Remove ${user.email} from this organization? Their account and other memberships are not deleted.`}
            label={`Remove ${user.email}`} disabled={action.isPending}
            onConfirm={() => action.mutate({ path: `/memberships/${membership.id}`, method: 'DELETE', version: membership.version })} />
        )}
        <ActionResult error={action.error} success={action.isSuccess} />
      </Stack>
    </Paper>
  )
}

function InvitationManagement({ api, subject, organizationId, canRevoke }: { api: ApiRequest; subject: string; organizationId: string; canRevoke: boolean }) {
  const [view, setView] = useState<'pending' | 'history'>('pending')
  const [cursors, setCursors] = useState<(string | null)[]>([null])
  const [resendTarget, setResendTarget] = useState<Invitation | null>(null)
  const cursor = cursors[cursors.length - 1]
  const invitations = useQuery({
    queryKey: ['invitations', subject, organizationId, view, cursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25', view })
      if (cursor) params.set('cursor', cursor)
      return api<Page<Invitation>>(`/invitations?${params}`, { tenantId: organizationId })
    },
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
      <Tabs value={view} onChange={(_, value: 'pending' | 'history') => { setView(value); setCursors([null]) }} aria-label="Invitation view">
        <Tab id="invitations-pending-tab" aria-controls="invitations-panel" value="pending" label="Pending" />
        <Tab id="invitations-history-tab" aria-controls="invitations-panel" value="history" label="History" />
      </Tabs>
      <Box role="tabpanel" id="invitations-panel" aria-labelledby={`invitations-${view}-tab`}>
      {invitations.isLoading && <CircularProgress aria-label="Loading invitations" />}
      {invitations.error && <ErrorAlert error={invitations.error} />}
      {invitations.data?.items.length === 0 && <Typography>{view === 'pending' ? 'No pending invitations.' : 'No invitation history.'}</Typography>}
      <Stack spacing={1}>
        {invitations.data?.items.map((invitation) => (
          <Paper key={invitation.id} variant="outlined" sx={{ p: 2 }}>
            <Typography>{invitation.email} — {invitation.role} — {invitation.status}</Typography>
            <Typography variant="body2">Expires: {new Date(invitation.expiresAt).toLocaleString()}</Typography>
            {canRevoke && invitation.status === 'pending' && (
              <>
              <Button startIcon={<ForwardToInboxOutlined />} disabled={resend.isPending} onClick={() => { resend.reset(); setResendTarget(invitation) }}>Resend {invitation.email}</Button>
              <ConfirmAction title="Revoke invitation?" description={`The invitation for ${invitation.email} will no longer be usable.`}
                label={`Revoke ${invitation.email}`} disabled={action.isPending}
                onConfirm={() => action.mutate({ path: `/invitations/${invitation.id}/revoke`, method: 'POST', version: invitation.version })} />
              </>
            )}
          </Paper>
        ))}
      </Stack>
      {cursors.length > 1 && <Button onClick={() => setCursors((previous) => previous.slice(0, -1))}>Previous invitations</Button>}
      {invitations.data?.nextCursor && <Button onClick={() => setCursors((previous) => [...previous, invitations.data!.nextCursor])}>Next invitations</Button>}
      </Box>
      <ActionResult error={action.error} success={action.isSuccess} />
      {resend.isSuccess && <Alert severity="success">Replacement invitation queued. Email delivery is not guaranteed.</Alert>}
      <Dialog open={resendTarget !== null} onClose={() => { if (!resend.isPending) setResendTarget(null) }} aria-labelledby="resend-title" aria-describedby="resend-description">
        <DialogTitle id="resend-title">Resend invitation?</DialogTitle>
        <DialogContent>
          <DialogContentText id="resend-description">
            A new link will be sent to {resendTarget?.email}. The previous link will stop working and the new link expires in six days.
          </DialogContentText>
          {resend.error && (resend.error instanceof ApiError && resend.error.problemType?.endsWith(':invitation-resend-rate-limited')
            ? <Alert severity="error">This invitation was resent recently. Wait a minute before trying again.</Alert>
            : <ErrorAlert error={resend.error} />)}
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
  const [cursor, setCursor] = useState<string | null>(null)
  const audit = useQuery({
    queryKey: ['audit', subject, organizationId, cursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25' })
      if (cursor) params.set('cursor', cursor)
      return api<Page<AuditRecord>>(`/audit-records?${params}`, { tenantId: organizationId })
    },
  })
  return (
    <Box component="section" aria-labelledby="audit-heading">
      <Typography id="audit-heading" component="h2" variant="h5">Audit history</Typography>
      {audit.isLoading && <CircularProgress aria-label="Loading audit history" />}
      {audit.error && <ErrorAlert error={audit.error} />}
      {audit.data?.items.length === 0 && <Typography>No audit records.</Typography>}
      <Stack spacing={1}>
        {audit.data?.items.map((record) => (
          <Paper key={record.id} variant="outlined" sx={{ p: 2 }}>
            <Typography>{record.action} — {new Date(record.occurredAt).toLocaleString()}</Typography>
            <Typography variant="body2">{record.actorType}: {record.actorId} · {record.targetType}: {record.targetId}</Typography>
            {record.reason && <Typography variant="body2">Reason: {record.reason}</Typography>}
          </Paper>
        ))}
      </Stack>
      {cursor && <Button onClick={() => setCursor(null)}>First page</Button>}
      {audit.data?.nextCursor && <Button onClick={() => setCursor(audit.data.nextCursor)}>Next page</Button>}
    </Box>
  )
}
