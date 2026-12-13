import { Alert, Button, CircularProgress, MenuItem, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { allPages, type ApiRequest, type Organization, type Role, type TenantUser } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { pendingRequest } from '../../shared/idempotency'

export function OrganizationPage({ api, subject }: { api: ApiRequest; subject: string }) {
  const { organizationId = '' } = useParams()
  const [email, setEmail] = useState('')
  const [roleId, setRoleId] = useState('')
  const [sent, setSent] = useState(false)
  const organizations = useQuery({
    queryKey: ['organizations', subject],
    queryFn: () => allPages<Organization>(api, '/me/organizations'),
  })
  const selected = organizations.data?.find((organization) => organization.id === organizationId)
  const users = useQuery({
    queryKey: ['users', subject, organizationId],
    queryFn: () => allPages<TenantUser>(api, '/users', organizationId),
    enabled: Boolean(selected),
  })
  const roles = useQuery({
    queryKey: ['roles', subject, organizationId],
    queryFn: () => api<Role[]>('/roles', { tenantId: organizationId }),
    enabled: Boolean(selected),
  })
  const actorRole = roles.data?.find((role) => role.code === selected?.role)
  const canInvite = actorRole?.permissions.includes('invitation.write') ?? false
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
    onSuccess: () => { setEmail(''); setRoleId(''); setSent(true) },
  })

  if (organizations.isLoading) return <CircularProgress aria-label="Loading organization" />
  if (organizations.error) return <ErrorAlert error={organizations.error} />
  if (!selected) return <Alert severity="error">This organization is not available. <Link to="/">Return to organizations</Link></Alert>
  const submit = (event: FormEvent) => { event.preventDefault(); setSent(false); invitation.mutate() }
  return (
    <Stack spacing={3}>
      <Link to="/">All organizations</Link>
      <Typography variant="h4">{selected.name}</Typography>
      <Typography>Your role: {selected.role}</Typography>
      <Typography variant="h5">Members</Typography>
      {users.isLoading && <CircularProgress aria-label="Loading members" />}
      {users.error && <ErrorAlert error={users.error} />}
      {users.data?.map((user) => <Typography key={user.id}>{user.displayName} — {user.email} ({user.status})</Typography>)}
      {roles.error && <ErrorAlert error={roles.error} />}
      {canInvite && (
        <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
          <Typography variant="h5">Invite a user</Typography>
          <Typography>Invitations expire after six days. The recipient must sign in with a verified matching email.</Typography>
          <TextField label="Email" type="email" required value={email} onChange={(event) => setEmail(event.target.value)} />
          <TextField select label="Role" required value={roleId} onChange={(event) => setRoleId(event.target.value)} sx={{ minWidth: 200 }}>
            {roles.data?.filter((role) => role.code !== 'Owner').map((role) => <MenuItem key={role.id} value={role.id}>{role.code}</MenuItem>)}
          </TextField>
          {invitation.error && <ErrorAlert error={invitation.error} />}
          {sent && <Alert severity="success">Invitation created for delivery. Email delivery is not guaranteed.</Alert>}
          <Button type="submit" variant="contained" disabled={invitation.isPending || !email.trim() || !roleId}>{invitation.isPending ? 'Inviting…' : 'Send invitation'}</Button>
        </Stack>
      )}
    </Stack>
  )
}
