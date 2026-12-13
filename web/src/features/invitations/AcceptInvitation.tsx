import { Alert, Button, Stack, Typography } from '@mui/material'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { clearInvitation, getInvitation } from './invitationToken'

export function AcceptInvitation({ api, subject }: { api: ApiRequest; subject: string }) {
  const token = getInvitation()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const accept = useMutation({
    mutationFn: () => api<{ organizationId: string }>('/invitations/accept', { method: 'POST', body: { token } }),
    onSuccess: async (result) => {
      clearInvitation()
      await queryClient.invalidateQueries({ queryKey: ['profile', subject] })
      await queryClient.invalidateQueries({ queryKey: ['organizations', subject] })
      void navigate(`/organizations/${result.organizationId}`, { replace: true })
    },
  })
  if (!token) return <Alert severity="error">No invitation was found. Open your invitation link again. <Link to="/">Home</Link></Alert>
  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography variant="h4">Accept invitation</Typography>
      <Typography>Sign in with the verified email address that received this invitation.</Typography>
      {accept.error && <ErrorAlert error={accept.error} />}
      <Button variant="contained" disabled={accept.isPending} onClick={() => accept.mutate()}>{accept.isPending ? 'Accepting…' : 'Accept invitation'}</Button>
    </Stack>
  )
}
