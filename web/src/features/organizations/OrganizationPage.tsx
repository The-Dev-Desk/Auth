import PersonAddOutlined from '@mui/icons-material/PersonAddOutlined'
import { Alert, Box, Button, Chip, CircularProgress, Dialog, DialogContent, DialogTitle, MenuItem, Paper, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Typography } from '@mui/material'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Page, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'
import { delegableRoles } from './delegableRoles'
import { OrganizationAdministration } from './OrganizationAdministration'
import { OrganizationId } from './OrganizationId'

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
  const [memberSearchInput, setMemberSearchInput] = useState('')
  const [memberSearch, setMemberSearch] = useState('')
  const [memberCursors, setMemberCursors] = useState<(string | null)[]>([null])
  const memberCursor = memberCursors[memberCursors.length - 1]
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const selected = organization.data
  const users = useQuery({
    queryKey: ['users', subject, organizationId, memberSearch, memberCursor],
    queryFn: () => {
      const params = new URLSearchParams({ pageSize: '25', sort: 'email', search: memberSearch })
      if (memberCursor) params.set('cursor', memberCursor)
      return api<Page<TenantUser>>(`/users?${params}`, { tenantId: organizationId })
    },
    enabled: Boolean(selected),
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
      const result = await api<{ invitationsEnabled?: unknown }>('/capabilities')
      if (typeof result?.invitationsEnabled !== 'boolean') throw new Error('Invalid capabilities response')
      return { invitationsEnabled: result.invitationsEnabled }
    },
    enabled: canInvite || Boolean(actorRole?.permissions.includes('invitation.read')),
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

  if (organization.isLoading) return <CircularProgress aria-label="Loading organization" />
  if (organization.error instanceof ApiError && organization.error.status === 404) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  if (organization.error) return <ErrorAlert error={organization.error} />
  if (!selected) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  const submit = (event: FormEvent) => { event.preventDefault(); if (!selectedRole) return; setSent(false); invitation.mutate() }
  return (
    <Stack spacing={4}>
      <Link to="/">All organizations</Link>
      <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
        <Typography component="h1" variant="h4">{selected.name}</Typography>
        <OrganizationId id={selected.id} />
        <Chip label={`Your role: ${selected.role}`} size="small" color="primary" variant="outlined" />
      </Stack>
      <Box component="section" aria-labelledby="members-heading">
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 2, flexWrap: 'wrap' }}>
          <Typography id="members-heading" component="h2" variant="h5">Members</Typography>
          {canInvite && capabilities.data?.invitationsEnabled === true &&
            <Button variant="contained" startIcon={<PersonAddOutlined />} onClick={() => { setSent(false); setInviteOpen(true) }}>Invite user</Button>}
        </Stack>
        {sent && <Alert severity="success" sx={{ mb: 2 }}>Invitation created for delivery. Email delivery is not guaranteed.</Alert>}
        <Stack component="form" direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ mb: 2 }} onSubmit={(event) => {
          event.preventDefault()
          setMemberCursors([null])
          setMemberSearch(memberSearchInput.trim())
        }}>
          <TextField label="Search members by email" value={memberSearchInput} onChange={(event) => setMemberSearchInput(event.target.value)} size="small"
            slotProps={{ htmlInput: { maxLength: 320 } }} />
          <Button type="submit">Search</Button>
        </Stack>
        {users.isLoading && <CircularProgress aria-label="Loading members" />}
        {users.error && <ErrorAlert error={users.error} />}
        {users.data && (users.data.items.length === 0 ? (
          <Typography color="text.secondary">{memberSearch ? 'No members match your search.' : 'No members are available to display.'}</Typography>
        ) : (
          <TableContainer component={Paper} variant="outlined">
            <Table aria-label="Organization members" size="small">
              <TableHead>
                <TableRow>
                  <TableCell scope="col">Email</TableCell>
                  <TableCell scope="col">Status</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {users.data.items.map((user) => (
                  <TableRow key={user.id}>
                    <TableCell component="th" scope="row">{user.email}</TableCell>
                    <TableCell><Chip size="small" label={user.status === 'active' ? 'Active' : user.status} variant="outlined" /></TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        ))}
        <Stack direction="row" spacing={1}>
          {memberCursors.length > 1 && <Button onClick={() => setMemberCursors((previous) => previous.slice(0, -1))}>Previous members</Button>}
          {users.data?.nextCursor && <Button onClick={() => setMemberCursors((previous) => [...previous, users.data!.nextCursor])}>Next members</Button>}
        </Stack>
      </Box>
      {roles.error && <ErrorAlert error={roles.error} />}
      {(canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.isLoading && <CircularProgress aria-label="Checking invitation availability" />}
      {(canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.error && <Alert severity="error">Could not check whether invitations are available. Refresh the page or contact support.</Alert>}
      {(canInvite || actorRole?.permissions.includes('invitation.read')) && capabilities.data?.invitationsEnabled === false && <Alert severity="info">Invitations are not available in this environment.</Alert>}
      {canInvite && capabilities.data?.invitationsEnabled === true && (
        <Dialog open={inviteOpen} onClose={() => setInviteOpen(false)} aria-labelledby="invite-heading" fullWidth maxWidth="sm">
          <DialogTitle id="invite-heading">Invite a user</DialogTitle>
          <DialogContent>
          <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start', pt: 1 }}>
            <Typography color="text.secondary">Invitations expire after six days. The recipient must sign in with a verified matching email.</Typography>
            <TextField label="Email" type="email" required value={email} onChange={(event) => { setEmail(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }} />
            <TextField select label="Role" required value={selectedRole ? roleId : ''} onChange={(event) => { setRoleId(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }}>
              {assignableRoles.map((role) => <MenuItem key={role.id} value={role.id}>{role.code === 'ReadOnly' ? 'Read only' : role.code}</MenuItem>)}
            </TextField>
            {selectedRole && <Typography variant="body2" color="text.secondary">{selectedRole.permissions.length
              ? `Permissions: ${selectedRole.permissions.map((permission) => permissionDescriptions[permission] ?? permission).join(', ')}.`
              : 'This role has no permissions.'}</Typography>}
            {invitation.error && (invitation.error instanceof ApiError && invitation.error.status === 404 ? (
              <Alert severity="error">Invitations are unavailable or your access has changed. Contact your administrator.</Alert>
            ) : <ErrorAlert error={invitation.error} />)}
            <Stack direction="row" spacing={1}>
              <Button type="submit" variant="contained" disabled={invitation.isPending || !email.trim() || !selectedRole}>{invitation.isPending ? 'Inviting…' : 'Send invitation'}</Button>
              <Button onClick={() => setInviteOpen(false)}>Cancel</Button>
            </Stack>
          </Stack>
          </DialogContent>
        </Dialog>
      )}
      {actorRole && (
        <OrganizationAdministration api={api} subject={subject} organization={selected} roles={roles.data ?? []}
          permissions={actorRole.permissions} users={users.data?.items ?? []}
          invitationsEnabled={capabilities.data?.invitationsEnabled === true} />
      )}
    </Stack>
  )
}
