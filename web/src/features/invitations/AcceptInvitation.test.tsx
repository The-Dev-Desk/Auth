// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError } from '../../shared/api'
import { AcceptInvitation } from './AcceptInvitation'
import { captureInvitation, getInvitation, invitationVerificationChannel } from './invitationToken'

afterEach(cleanup)

it('responds to verification in another tab without sending the invitation secret', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockResolvedValue({ organizationId: 'org' })
  const verificationTab = new BroadcastChannel(invitationVerificationChannel)
  const messages: unknown[] = []
  verificationTab.onmessage = (event: MessageEvent<unknown>) => { messages.push(event.data) }
  try {
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
      <AcceptInvitation api={api} subject="test-subject" email="member@example.test" emailVerified={false} />
    </MemoryRouter></QueryClientProvider>)
    expect(screen.queryByRole('button', { name: 'Accept invitation' })).toBeNull()
    verificationTab.postMessage('verification-complete')
    expect(await screen.findByRole('button', { name: 'Accept invitation' })).toBeTruthy()
    await waitFor(() => expect(messages).toEqual(['invitation-pending']))
    expect(api).not.toHaveBeenCalled()
    expect(getInvitation()).toBe('secret')
    fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
    await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations/accept', { method: 'POST', body: { token: 'secret' } }))
  } finally {
    verificationTab.close()
  }
})

it('sends the invitation secret only in the acceptance body and clears it on success', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockResolvedValue({ organizationId: 'org' })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><AcceptInvitation api={api} subject="test-subject" email="member@example.test" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )
  expect(screen.getByText('member@example.test')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations/accept', { method: 'POST', body: { token: 'secret' } }))
  await waitFor(() => expect(getInvitation()).toBeNull())
})

it('explains an unavailable invitation without revealing its status', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:resource-inaccessible', 'Resource not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><AcceptInvitation api={api} subject="test-subject" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByText(/Check that you signed in with the email/)).toBeTruthy()
  expect(getInvitation()).toBe('secret')
})

it('explains how to recover from an email identity conflict without discarding the invitation', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockRejectedValue(new ApiError(409, 'urn:identity:errors:email-already-registered', 'Email already registered'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <AcceptInvitation api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)

  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByText(/sign in using your original account or contact support/i)).toBeTruthy()
  expect(getInvitation()).toBe('secret')
})

it.each([false, true, undefined])('retains the invitation after verification is rejected and accepts it on retry (%s)', async (emailVerified) => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn()
    .mockRejectedValueOnce(new ApiError(403, 'urn:identity:errors:identity-not-verified', 'Identity not verified'))
    .mockResolvedValueOnce({ organizationId: 'org' })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><AcceptInvitation api={api} subject="test-subject" emailVerified={emailVerified} /></MemoryRouter>
    </QueryClientProvider>,
  )

  if (emailVerified !== true) fireEvent.click(screen.getByRole('button', { name: 'I’ve verified my email' }))
  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByText(/please verify your email, then try again/i)).toBeTruthy()
  expect(screen.getByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(getInvitation()).toBe('secret')
  fireEvent.click(screen.getByRole('button', { name: 'I’ve verified my email' }))
  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  await waitFor(() => expect(getInvitation()).toBeNull())
  expect(api).toHaveBeenCalledTimes(2)
})
