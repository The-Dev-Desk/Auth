import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError, type ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'

export function AccountDeletion({ api, subject, signOut }: { api: ApiRequest; subject: string; signOut: () => Promise<void> }) {
  const [open, setOpen] = useState(false)
  const [confirmation, setConfirmation] = useState('')
  const [requested, setRequested] = useState(false)
  const [signOutFailed, setSignOutFailed] = useState(false)
  const profile = useQuery({ queryKey: ['profile', subject], queryFn: () => api<{ id: string }>('/me'), retry: false })
  const capabilities = useQuery({
    queryKey: ['account-deletion-capability', subject],
    queryFn: async () => {
      const result = await api<{ accountDeletion?: unknown }>('/capabilities')
      if (typeof result.accountDeletion !== 'boolean') throw new Error('Invalid capabilities response')
      return result.accountDeletion
    },
    enabled: profile.isSuccess,
    retry: false,
  })
  const deletion = useMutation({
    mutationFn: async () => {
      const result = await api<{ status?: unknown }>('/me', { method: 'DELETE' })
      if (result?.status !== 'pending') throw new Error('The deletion request could not be confirmed. Your account may already be blocked.')
    },
    onSuccess: async () => {
      setRequested(true)
      setOpen(false)
      try {
        await signOut()
      } catch {
        setSignOutFailed(true)
      }
    },
  })

  if (requested) return (
    <Alert severity={signOutFailed ? 'warning' : 'success'}>
      Your account deletion was requested. Application access is blocked while processing continues.
      {signOutFailed && <Button onClick={() => void signOut().then(() => setSignOutFailed(false)).catch(() => setSignOutFailed(true))}>Sign out</Button>}
    </Alert>
  )
  if (profile.isLoading) return <Typography>Loading account settings…</Typography>
  if (profile.error) return <ErrorAlert error={profile.error} onRetry={() => void profile.refetch()} />
  if (capabilities.error) return <Alert severity="warning">Could not check whether account deletion is available.</Alert>
  if (capabilities.data !== true) return null

  const ownerConflict = deletion.error instanceof ApiError && deletion.error.status === 409 &&
    deletion.error.problemType?.endsWith(':ownership-transfer-required')
  const uncertain = deletion.error && (!(deletion.error instanceof ApiError) || deletion.error.status >= 500)
  const close = () => {
    if (deletion.isPending) return
    setOpen(false)
    setConfirmation('')
    deletion.reset()
  }
  return (
    <Stack spacing={2} sx={{ mt: 4, alignItems: 'flex-start' }}>
      <Button color="error" variant="outlined" onClick={() => setOpen(true)}>Delete account</Button>
      <Dialog open={open} onClose={close} aria-labelledby="delete-account-title">
        <DialogTitle id="delete-account-title">Delete your account?</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <Typography>This removes your memberships and requests deletion of your identity. You will be signed out and cannot undo this request.</Typography>
            <Typography>Transfer ownership of every active or archived organization first. Archived organizations must be restored before ownership can be transferred.</Typography>
            <Typography>Provider-wide session revocation is not available in this environment.</Typography>
            <TextField label="Type DELETE to confirm" value={confirmation} onChange={(event) => setConfirmation(event.target.value)} />
            {ownerConflict ? <Alert severity="error">Transfer ownership of all your organizations before deleting your account.</Alert>
              : deletion.error && <ErrorAlert error={deletion.error} />}
            {uncertain && <Typography>The request may have been accepted even though its result could not be confirmed. Your application access may already be blocked.</Typography>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button disabled={deletion.isPending} onClick={close}>Cancel</Button>
          <Button color="error" variant="contained" disabled={confirmation !== 'DELETE' || deletion.isPending}
            onClick={() => deletion.mutate()}>{deletion.isPending ? 'Requesting…' : 'Confirm deletion'}</Button>
        </DialogActions>
      </Dialog>
    </Stack>
  )
}
