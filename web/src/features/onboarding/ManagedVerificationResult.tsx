import { Alert, Box, Container, Link, Stack, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { completeHandoff, getHandoffCredential } from './verificationHandoff'

export function ManagedVerificationResult({ search, redirect = (url) => window.location.replace(url) }: {
  search: string; redirect?: (url: string) => void
}) {
  const [failed, setFailed] = useState(false)
  const started = useRef(false)
  useEffect(() => {
    if (started.current) return
    started.current = true
    void (async () => {
      try {
        const credential = getHandoffCredential()
        if (!credential) throw new Error('Missing handoff')
        const response = await fetch('/v1/verification-handoffs/resolve', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ credential }), cache: 'no-store', credentials: 'omit', redirect: 'error',
        })
        if (!response.ok) throw new Error('Handoff unavailable')
        const result: unknown = await response.json()
        if (!result || typeof result !== 'object' || !('verified' in result)) throw new Error('Invalid handoff response')
        if (result.verified === true && 'subject' in result && typeof result.subject === 'string' &&
            'email' in result && typeof result.email === 'string' && 'invitation' in result &&
            (result.invitation === null || typeof result.invitation === 'string')) {
          completeHandoff({ subject: result.subject, email: result.email, invitation: result.invitation })
          redirect(result.invitation ? '/invitations/accept?verification=complete' : '/?verification=complete')
          return
        }
        if (result.verified === false && !new URLSearchParams(search).has('handoff') &&
            'ticket' in result && typeof result.ticket === 'string') {
          const ticket = new URL(result.ticket)
          if (ticket.protocol !== 'https:' || ticket.username || ticket.password) throw new Error('Invalid verification URL')
          redirect(ticket.href)
          return
        }
        throw new Error('Verification incomplete')
      } catch {
        setFailed(true)
      }
    })()
  }, [redirect, search])

  if (!failed) return <TransitionLoading label="Checking your verification link" />
  return <Box sx={{ minHeight: '100vh', py: 6 }}><Container maxWidth="sm">
    <Stack component="main" spacing={2}>
      <Typography component="h1" variant="h4">Unable to continue verification</Typography>
      <Alert severity="warning">This link may have expired, or verification could not be completed. Return to the app to request another email.</Alert>
      <Link href="/">Continue to the app</Link>
    </Stack>
  </Container></Box>
}
