import { Alert, Box, Button, Container, Stack, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { brand } from '../../brand'
import { TransitionLoading } from '../../shared/TransitionLoading'
import { completeHandoff, getHandoffCredential } from './verificationHandoff'

const redirectTo = (url: string) => window.location.replace(url)

export function ManagedVerificationResult({ search, redirect = redirectTo }: {
  search: string; redirect?: (url: string) => void
}) {
  const [failure, setFailure] = useState<'invalid' | 'unavailable' | null>(null)
  const [attempt, setAttempt] = useState(0)
  const started = useRef(-1)
  useEffect(() => {
    if (started.current === attempt) return
    started.current = attempt
    void (async () => {
      try {
        const credential = getHandoffCredential()
        if (!credential) {
          setFailure('invalid')
          return
        }
        const response = await fetch('/v1/verification-handoffs/resolve', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ credential }), cache: 'no-store', credentials: 'omit', redirect: 'error',
        })
        if (response.status === 404) {
          setFailure('invalid')
          return
        }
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
        if (result.verified === false && new URLSearchParams(search).has('handoff')) {
          setFailure('invalid')
          return
        }
        throw new Error('Invalid handoff response')
      } catch {
        setFailure('unavailable')
      }
    })()
  }, [attempt, redirect, search])

  if (!failure) return <TransitionLoading label="Checking your verification link" />
  return <Box sx={{ minHeight: '100vh', bgcolor: 'background.default', py: { xs: 6, sm: 9 } }}><Container maxWidth="sm">
    <Box component="main" sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: { xs: 3, sm: 5 } }}>
      <Stack spacing={3} sx={{ alignItems: 'flex-start' }}>
        <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
          <Box component="img" src={brand.markUrl} alt="" sx={{ width: 36, height: 36 }} />
          <Typography variant="h6">{brand.name}</Typography>
        </Stack>
        <Typography component="h1" variant="h4">We couldn’t verify your email</Typography>
        {failure === 'unavailable' ? <>
          <Alert severity="warning">We’re having trouble checking your verification link. Please try again in a moment.</Alert>
          <Button variant="contained" onClick={() => { setFailure(null); setAttempt((value) => value + 1) }}>Try again</Button>
          <Button href="/">Continue to {brand.name}</Button>
        </> : <>
          <Alert severity="warning">This link may have expired or can no longer be used.</Alert>
          <Typography>Continue to {brand.name} and sign in if prompted to request another verification email. If you need help, contact support.</Typography>
          <Button variant="contained" href="/">Continue to {brand.name}</Button>
        </>}
      </Stack>
    </Box>
  </Container></Box>
}
