// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { InvitationSignIn } from './InvitationSignIn'

const auth = vi.hoisted(() => ({ loginWithRedirect: vi.fn() }))
vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => auth }))

beforeEach(() => {
  sessionStorage.setItem('identity.invitation', 'secret')
  auth.loginWithRedirect.mockReset().mockResolvedValue(undefined)
})
afterEach(() => { cleanup(); vi.restoreAllMocks(); sessionStorage.clear() })

function show() {
  render(<StrictMode><QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <InvitationSignIn />
  </MemoryRouter></QueryClientProvider></StrictMode>)
}

it.each([
  ['existing', false],
  ['new', true],
] as const)('opens the %s account screen once with the invited email', async (status, signup) => {
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: 'member@example.test', accountStatus: status }),
    { status: 200, headers: { 'Content-Type': 'application/json' } },
  ))
  show()
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledExactlyOnceWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: {
      login_hint: 'member@example.test',
      ...(signup ? { screen_hint: 'signup' } : {}),
      'ext-invitation': status,
    },
  }))
  const request = fetchMock.mock.calls[0][1]
  expect(request?.body).toBe(JSON.stringify({ token: 'secret' }))
  expect(request?.cache).toBe('no-store')
  expect(request?.credentials).toBe('omit')
})

it('offers a choice when account status is inconclusive', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown' }), { status: 200 },
  ))
  show()
  fireEvent.click(await screen.findByRole('button', { name: 'Create account' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'member@example.test', screen_hint: 'signup' },
  })
})

it('routes SSO sign-in to the validated invitation connection', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown', ssoConnection: 'customer-connection' }),
    { status: 200 },
  ))
  show()
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with SSO' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'member@example.test', connection: 'customer-connection' },
  })
})

it('allows sign-in for an already accepted invitation without disclosing an email', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: null, accountStatus: 'accepted' }), { status: 200 },
  ))
  show()
  expect(await screen.findByRole('heading', { name: 'Invitation already accepted' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Create account' })).toBeNull()
  expect(auth.loginWithRedirect).not.toHaveBeenCalled()
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { prompt: 'login' },
  })
})

it('allows SSO sign-in for an already accepted invitation without disclosing an email', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ email: null, accountStatus: 'accepted', ssoConnection: 'customer-connection' }), { status: 200 },
  ))
  show()
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with SSO' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { prompt: 'login', connection: 'customer-connection' },
  })
})

it('shows an error for an invalid or expired invitation', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(
    JSON.stringify({ type: 'urn:identity:errors:resource-inaccessible' }),
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  ))
  show()
  expect(await screen.findByText(/invitation is unavailable/i)).toBeTruthy()
  expect(auth.loginWithRedirect).not.toHaveBeenCalled()
})

it('offers an explicit fallback if preparation is unavailable', async () => {
  vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('network failure'))
  show()
  expect(await screen.findByText(/couldn’t check your invitation/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign in' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create account' })).toBeTruthy()
})

it('treats a missing preparation endpoint as unavailable rather than an invalid invitation', async () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(null, { status: 404 }))
  show()
  expect(await screen.findByText(/couldn’t check your invitation/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign in' })).toBeTruthy()
})
