import { Alert, Box, Button, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, Divider, Stack, Typography } from '@mui/material'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { ApiRequest } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'

type Status = 'not-configured' | 'pending' | 'active' | 'disabled'

export function SsoSetup({ api, subject, organizationId }: { api: ApiRequest; subject: string; organizationId: string }) {
  const [ticket, setTicket] = useState<string | null>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const [confirmDisable, setConfirmDisable] = useState(false)
  const queryClient = useQueryClient()
  const statusKey = ['sso-status', subject, organizationId]
  const status = useQuery({
    queryKey: statusKey,
    queryFn: async () => {
      const response = await api<{ status: unknown }>(`/organizations/${organizationId}/sso`, { tenantId: organizationId })
      if (typeof response.status !== 'string' || !['not-configured', 'pending', 'active', 'disabled'].includes(response.status)) throw new Error('Invalid SSO status')
      return response.status as Status
    },
  })

  const start = async () => {
    setPending(true)
    setTicket(null)
    setError(null)
    try {
      const response = await api<{ ticket: string }>(`/organizations/${organizationId}/sso/setup`, {
        method: 'POST', tenantId: organizationId,
      })
      const url = new URL(response.ticket)
      if (url.protocol !== 'https:' || url.username || url.password) throw new Error('Invalid SSO setup link')
      setTicket(url.href)
      await queryClient.invalidateQueries({ queryKey: statusKey })
    } catch (reason) {
      setError(reason)
    } finally {
      setPending(false)
    }
  }

  const update = async (action: 'activate' | 'disable') => {
    setPending(true)
    setError(null)
    setTicket(null)
    try {
      await api(`/organizations/${organizationId}/sso/${action}`, { method: 'POST', tenantId: organizationId })
      await queryClient.invalidateQueries({ queryKey: statusKey })
    } catch (reason) {
      setError(reason)
      if (action === 'disable') await queryClient.invalidateQueries({ queryKey: statusKey })
    } finally {
      setPending(false)
      setConfirmDisable(false)
    }
  }

  return (
    <>
      <Divider flexItem />
      <Box component="section" aria-labelledby="sso-setup-heading">
        <Stack spacing={1} sx={{ alignItems: 'flex-start' }}>
          <Typography id="sso-setup-heading" component="h3" variant="subtitle1" sx={{ fontWeight: 600 }}>Single sign-on</Typography>
          <Typography variant="body2" color="text.secondary">
            Configure your identity provider using Auth0’s hosted assistant. The setup link is private and expires.
          </Typography>
          {status.isLoading && <Typography>Checking SSO status…</Typography>}
          {status.error && <ErrorAlert error={status.error} onRetry={() => void status.refetch()} />}
          {status.data && <Typography variant="body2">Status: {status.data === 'not-configured' ? 'Not configured' : status.data}</Typography>}
          {status.data === 'active' && <Typography variant="body2">
            Share this sign-in link with members: <a href={`/sso?organization=${encodeURIComponent(organizationId)}`}>Organization SSO sign-in</a>
          </Typography>}
          {status.data && status.data !== 'disabled' && <Button disabled={pending} onClick={() => void start()}>{ticket ? 'Request a new setup link' : 'Set up SSO'}</Button>}
          {error != null && <ErrorAlert error={error} />}
          {ticket && <>
            <Alert severity="info">Open the link promptly. Do not share it with anyone who should not configure SSO.</Alert>
            <Button component="a" href={ticket} target="_blank" rel="noopener noreferrer" variant="contained">Open setup assistant</Button>
          </>}
          {status.data === 'pending' &&
            <Button disabled={pending} onClick={() => void update('activate')}>Check and activate SSO</Button>}
          {status.data === 'disabled' && <Typography variant="body2">Reactivation is not available yet. Contact an operator.</Typography>}
          {(status.data === 'active' || status.data === 'pending') &&
            <Button color="error" disabled={pending} onClick={() => setConfirmDisable(true)}>Disable SSO access</Button>}
          {status.data === 'disabled' &&
            <Button disabled={pending} onClick={() => void update('disable')}>Retry setup session revocation</Button>}
          <Dialog open={confirmDisable} onClose={() => { if (!pending) setConfirmDisable(false) }} aria-labelledby="disable-sso-title">
            <DialogTitle id="disable-sso-title">Disable SSO access?</DialogTitle>
            <DialogContent>
              <DialogContentText>SSO users will lose access to this application. The app will request revocation of setup sessions, but Auth0 processes revocation asynchronously. This does not disable the Auth0 connection. Make sure a database administrator can still sign in.</DialogContentText>
            </DialogContent>
            <DialogActions>
              <Button disabled={pending} onClick={() => setConfirmDisable(false)}>Cancel</Button>
              <Button color="error" disabled={pending} onClick={() => void update('disable')}>Disable SSO access</Button>
            </DialogActions>
          </Dialog>
        </Stack>
      </Box>
    </>
  )
}
