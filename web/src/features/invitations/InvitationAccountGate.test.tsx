// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { InvitationAccountGate } from './InvitationAccountGate'

const auth = vi.hoisted(() => ({ logout: vi.fn(), loginWithRedirect: vi.fn() }))
vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => auth }))

beforeEach(() => {
  sessionStorage.setItem('identity.invitation', 'secret')
  localStorage.clear()
  auth.logout.mockReset().mockResolvedValue(undefined)
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: 'invited@example.test', accountStatus: 'existing', organizationName: 'Example' }), { status: 200 },
  ))
})
afterEach(() => { cleanup(); vi.restoreAllMocks(); sessionStorage.clear(); localStorage.clear() })

it('asks before switching a different account without discarding the invitation', async () => {
  const api = vi.fn()
  render(<StrictMode><QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationAccountGate api={api} subject="other" email="other@example.test" emailVerified />
  </MemoryRouter></QueryClientProvider></StrictMode>)
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with another account' }))
  await waitFor(() => expect(auth.logout).toHaveBeenCalledExactlyOnceWith({
    logoutParams: { returnTo: window.location.origin },
  }))
  expect(localStorage.getItem('identity.session-switch')).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  expect(api).not.toHaveBeenCalled()
})

it('proceeds with a matching account without ending the session', async () => {
  const api = vi.fn().mockResolvedValue({ organizationId: 'org' })
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationAccountGate api={api} subject="member" email="INVITED@example.test" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
  await waitFor(() => expect(api).toHaveBeenCalledOnce())
  expect(auth.logout).not.toHaveBeenCalled()
})

it('reports when sign-out cannot start', async () => {
  auth.logout.mockRejectedValue(new Error('logout failed'))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationAccountGate api={vi.fn()} subject="other" email="other@example.test" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with another account' }))
  expect(await screen.findByText(/unable to switch accounts safely/i)).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('does not attempt acceptance or switch accounts for an invalid invitation', async () => {
  vi.mocked(fetch).mockResolvedValue(new Response(
    JSON.stringify({ type: 'urn:identity:errors:resource-inaccessible' }),
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  ))
  const api = vi.fn()
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationAccountGate api={api} subject="other" email="other@example.test" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/invitation is unavailable/i)).toBeTruthy()
  expect(api).not.toHaveBeenCalled()
  expect(auth.logout).not.toHaveBeenCalled()
})

it('requires organization details before accepting a pending invitation', async () => {
  vi.mocked(fetch).mockResolvedValue(new Response(
    JSON.stringify({ email: 'invited@example.test', accountStatus: 'existing' }), { status: 200 },
  ))
  const api = vi.fn()
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationAccountGate api={api} subject="member" email="invited@example.test" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/unable to identify the inviting organization/i)).toBeTruthy()
  expect(api).not.toHaveBeenCalled()
})
