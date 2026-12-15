import { Alert, Box, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, MenuItem, Paper, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { allPages, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { delegableRoles } from './delegableRoles'

type Membership = { id: string; userId: string; role: string; isActive: boolean; version: number }
type VersionedOrganization = { id: string; name: string; version: number }
type Invitation = { id: string; email: string; role: string; expiresAt: string; status: string; version: number }
type AuditRecord = { id: string; action: string; actorType: string; actorId: string; targetType: string; targetId: string; occurredAt: string; reason: string | null }
type AdminProps = { api: ApiRequest; subject: string; organization: Organization; roles: Role[]; permissions: string[]; users: TenantUser[]; invitationsEnabled: boolean }
type Action = { path: string; method: 'POST' | 'PATCH' | 'DELETE'; version: number; body?: object }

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
  const memberships = useQuery({
    queryKey: ['memberships', subject, organization.id],
    queryFn: () => allPages<Membership>(api, '/memberships', organization.id),
    enabled: canManageMembers,
  })
  return (
    <>
      {can('organization.write') && <OrganizationSettings {...props} memberships={memberships.data ?? []} />}
      {(canManageMembers || can('user.write')) && (
        <Box component="section" aria-labelledby="manage-members-heading">
          <Typography id="manage-members-heading" component="h2" variant="h5" sx={{ mb: 2 }}>Manage members</Typography>
          {memberships.isLoading && canManageMembers && <CircularProgress aria-label="Loading memberships" />}
          {memberships.error && <ErrorAlert error={memberships.error} />}
          <Stack spacing={2}>
            {users.map((user) => (
              <MemberControls key={user.id} api={api} subject={subject} organizationId={organization.id} user={user}
                membership={memberships.data?.find((item) => item.userId === user.id)}
                roles={assignableRoles}
                canChangeRole={can('membership.write')} canRemove={can('user.delete')} canEdit={can('user.write')} />
            ))}
          </Stack>
        </Box>
      )}
      {can('invitation.read') && invitationsEnabled && <InvitationManagement api={api} subject={subject} organizationId={organization.id} canRevoke={can('invitation.write')} />}
      {can('audit.read') && <AuditHistory api={api} subject={subject} organizationId={organization.id} />}
    </>
  )
}

function OrganizationSettings({ api, subject, organization, users, memberships }: AdminProps & { memberships: Membership[] }) {
  const navigate = useNavigate()
  const [name, setName] = useState(organization.name)
  const [nameVersion, setNameVersion] = useState<number | null>(null)
  const [newOwnerUserId, setNewOwnerUserId] = useState('')
  const [reason, setReason] = useState('')
  const detail = useQuery({
    queryKey: ['organization-detail', subject, organization.id],
    queryFn: () => api<VersionedOrganization>(`/organizations/${organization.id}`, { tenantId: organization.id }),
  })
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
  const candidates = users.filter((user) => user.status === 'active' && memberships.some((member) => member.userId === user.id && member.isActive && member.role !== 'Owner'))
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
                <TextField select label="New owner" value={newOwnerUserId} onChange={(event) => setNewOwnerUserId(event.target.value)} sx={{ width: '100%', maxWidth: 400 }}>
                  {candidates.map((user) => <MenuItem key={user.id} value={user.id}>{user.email}</MenuItem>)}
                </TextField>
                <TextField label="Transfer reason" value={reason} onChange={(event) => setReason(event.target.value)} slotProps={{ htmlInput: { maxLength: 1000 } }} sx={{ width: '100%', maxWidth: 400 }} />
                <ConfirmAction title="Transfer ownership?" description={`${candidates.find((user) => user.id === newOwnerUserId)?.email ?? 'The selected member'} becomes the owner and your role becomes Admin.`}
                  label="Transfer ownership" disabled={action.isPending || !newOwnerUserId || !reason.trim()}
                  onConfirm={() => action.mutate({ path: `/organizations/${organization.id}/ownership-transfers`, method: 'POST', version: detail.data.version, body: { newOwnerUserId, reason: reason.trim() } })} />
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

function MemberControls({ api, subject, organizationId, user, membership, roles, canChangeRole, canRemove, canEdit }: {
  api: ApiRequest; subject: string; organizationId: string; user: TenantUser; membership?: Membership; roles: Role[]
  canChangeRole: boolean; canRemove: boolean; canEdit: boolean
}) {
  const [roleChange, setRoleChange] = useState<{ code: string; version: number } | null>(null)
  const [editing, setEditing] = useState<{ name: string; version: number } | null>(null)
  const action = useAdminAction(api, subject, organizationId)
  const saveName = (event: FormEvent) => {
    event.preventDefault()
    if (editing) action.mutate(
      { path: `/users/${user.id}`, method: 'PATCH', version: editing.version, body: { displayName: editing.name.trim() } },
      { onSuccess: () => setEditing(null) },
    )
  }
  return (
    <Paper variant="outlined" sx={{ p: 2 }}>
      <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
        <Typography component="h3" variant="subtitle1">{user.email}</Typography>
        {membership && <Typography variant="body2">Role: {membership.role}</Typography>}
        {canEdit && !editing && <Button onClick={() => setEditing({ name: user.displayName, version: user.version })}>Edit name</Button>}
        {canEdit && editing && (
          <Stack component="form" onSubmit={saveName} direction={{ xs: 'column', sm: 'row' }} spacing={1}>
            <TextField size="small" label={`Display name for ${user.email}`} required value={editing.name}
              onChange={(event) => setEditing({ ...editing, name: event.target.value })} slotProps={{ htmlInput: { maxLength: 200 } }} />
            <Button type="submit" disabled={action.isPending || !editing.name.trim()}>Save name</Button>
            <Button onClick={() => setEditing(null)}>Cancel</Button>
          </Stack>
        )}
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
  const invitations = useQuery({
    queryKey: ['invitations', subject, organizationId],
    queryFn: () => allPages<Invitation>(api, '/invitations', organizationId),
  })
  const action = useAdminAction(api, subject, organizationId)
  return (
    <Box component="section" aria-labelledby="invitations-heading">
      <Typography id="invitations-heading" component="h2" variant="h5">Invitations</Typography>
      {invitations.isLoading && <CircularProgress aria-label="Loading invitations" />}
      {invitations.error && <ErrorAlert error={invitations.error} />}
      {invitations.data?.length === 0 && <Typography>No invitations.</Typography>}
      <Stack spacing={1}>
        {invitations.data?.map((invitation) => (
          <Paper key={invitation.id} variant="outlined" sx={{ p: 2 }}>
            <Typography>{invitation.email} — {invitation.role} — {invitation.status}</Typography>
            <Typography variant="body2">Expires: {new Date(invitation.expiresAt).toLocaleString()}</Typography>
            {canRevoke && invitation.status === 'pending' && (
              <ConfirmAction title="Revoke invitation?" description={`The invitation for ${invitation.email} will no longer be usable.`}
                label={`Revoke ${invitation.email}`} disabled={action.isPending}
                onConfirm={() => action.mutate({ path: `/invitations/${invitation.id}/revoke`, method: 'POST', version: invitation.version })} />
            )}
          </Paper>
        ))}
      </Stack>
      <ActionResult error={action.error} success={action.isSuccess} />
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
