import { Alert, Box, Button, Chip, CircularProgress, MenuItem, Paper, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Typography } from '@mui/material'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { allPages, ApiError, type ApiRequest, type Organization, type Role, type TenantUser } from '../../shared/api'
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
    <Stack spacing={4}>
      <Link to="/">All organizations</Link>
      <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
        <Typography component="h1" variant="h4">{selected.name}</Typography>
        <Chip label={`Your role: ${selected.role}`} size="small" color="primary" variant="outlined" />
      </Stack>
      <Box component="section" aria-labelledby="members-heading">
        <Typography id="members-heading" component="h2" variant="h5" sx={{ mb: 2 }}>Members</Typography>
        {users.isLoading && <CircularProgress aria-label="Loading members" />}
        {users.error && <ErrorAlert error={users.error} />}
        {users.data && (users.data.length === 0 ? (
          <Typography color="text.secondary">No members are available to display.</Typography>
        ) : (
          <TableContainer component={Paper} variant="outlined">
            <Table aria-label="Organization members" size="small">
              <TableHead>
                <TableRow>
                  <TableCell scope="col">Name</TableCell>
                  <TableCell scope="col">Email</TableCell>
                  <TableCell scope="col">Status</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {users.data.map((user) => (
                  <TableRow key={user.id}>
                    <TableCell component="th" scope="row">{user.displayName}</TableCell>
                    <TableCell>{user.email}</TableCell>
                    <TableCell><Chip size="small" label={user.status} variant="outlined" /></TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        ))}
      </Box>
      {roles.error && <ErrorAlert error={roles.error} />}
      {canInvite && (
        <Paper component="section" aria-labelledby="invite-heading" variant="outlined" sx={{ p: { xs: 2, sm: 3 }, bgcolor: 'background.default' }}>
          <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
            <Typography id="invite-heading" component="h2" variant="h5">Invite a user</Typography>
            <Typography color="text.secondary">Invitations expire after six days. The recipient must sign in with a verified matching email.</Typography>
            <TextField label="Email" type="email" required value={email} onChange={(event) => { setEmail(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }} />
            <TextField select label="Role" required value={roleId} onChange={(event) => { setRoleId(event.target.value); setSent(false) }} sx={{ width: '100%', maxWidth: 400 }}>
              {roles.data?.filter((role) => role.code !== 'Owner').map((role) => <MenuItem key={role.id} value={role.id}>{role.code}</MenuItem>)}
            </TextField>
            {invitation.error && (invitation.error instanceof ApiError && invitation.error.status === 404 ? (
              <Alert severity="error">Invitations are unavailable or your access has changed. Contact your administrator.</Alert>
            ) : <ErrorAlert error={invitation.error} />)}
            {sent && <Alert severity="success">Invitation created for delivery. Email delivery is not guaranteed.</Alert>}
            <Button type="submit" variant="contained" disabled={invitation.isPending || !email.trim() || !roleId}>{invitation.isPending ? 'Inviting…' : 'Send invitation'}</Button>
          </Stack>
        </Paper>
      )}
    </Stack>
  )
}
