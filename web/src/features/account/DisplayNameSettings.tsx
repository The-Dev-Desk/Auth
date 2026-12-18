import { Alert, Button, Stack, TextField, Typography } from '@mui/material'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import type { ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { useDisplayName } from './useDisplayName'

type DisplayName = { displayName: string | null }

export function DisplayNameSettings({ api, subject }: { api: ApiRequest; subject: string }) {
  const { capability, profile } = useDisplayName(api, subject)
  if (capability.isLoading) return <Typography>Loading account settings…</Typography>
  if (capability.error) return <ErrorAlert error={capability.error} onRetry={() => void capability.refetch()} />
  if (!capability.data) return <Typography>Display name editing is not enabled for this deployment.</Typography>
  if (profile.isLoading) return <Typography>Loading display name…</Typography>
  if (profile.error && !profile.data) return <ErrorAlert error={profile.error} onRetry={() => void profile.refetch()} />
  if (!profile.data) return <Alert severity="error">Unable to load your display name.</Alert>
  return <>
    {profile.error && <ErrorAlert error={profile.error} onRetry={() => void profile.refetch()} />}
    <DisplayNameForm api={api} subject={subject} initial={profile.data.displayName} />
  </>
}

function DisplayNameForm({ api, subject, initial }: { api: ApiRequest; subject: string; initial: string | null }) {
  const [editedName, setEditedName] = useState<string | null>(null)
  const name = editedName ?? initial ?? ''
  const queryClient = useQueryClient()
  const update = useMutation({
    mutationFn: async (displayName: string) => {
      const result = await api<DisplayName>('/me/display-name', { method: 'PUT', body: { displayName } })
      if (result?.displayName !== displayName) throw new Error('The display name update could not be confirmed.')
      return result
    },
    onSuccess: (result) => {
      queryClient.setQueryData(['display-name', subject], result)
      setEditedName(null)
    },
  })
  const submit = (event: FormEvent) => {
    event.preventDefault()
    update.mutate(name.trim())
  }
  return (
    <Stack component="form" onSubmit={submit} spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography>Your display name is shared across your organizations.</Typography>
      <TextField label="Display name" value={name} disabled={update.isPending} onChange={(event) => { setEditedName(event.target.value); update.reset() }}
        required slotProps={{ htmlInput: { maxLength: 100 } }} sx={{ width: '100%', maxWidth: 400 }} />
      {update.error && <>
        <ErrorAlert error={update.error} />
        <Typography color="text.secondary">The update may have reached the identity provider. Reopen account settings to check before retrying.</Typography>
      </>}
      {update.isSuccess && <Alert severity="success">Display name updated.</Alert>}
      <Button type="submit" variant="contained" disabled={update.isPending || !name.trim()}>
        {update.isPending ? 'Saving…' : 'Save display name'}
      </Button>
    </Stack>
  )
}
