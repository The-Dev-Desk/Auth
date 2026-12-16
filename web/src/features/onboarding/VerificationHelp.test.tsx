// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { StrictMode } from 'react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { VerificationHelp } from './VerificationHelp'

const auth = vi.hoisted(() => ({
  getAccessTokenSilently: vi.fn(),
  loginWithRedirect: vi.fn(),
  logout: vi.fn(),
  user: undefined as { sub: string } | undefined,
}))
vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => auth }))

beforeEach(() => {
  vi.resetAllMocks()
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'false')
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  auth.logout.mockResolvedValue(undefined)
  auth.user = undefined
})
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  vi.unstubAllEnvs()
})

function renderHelp(email?: string) {
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={['/invitations/accept']}><VerificationHelp action="accepting this invitation" email={email} /></MemoryRouter></QueryClientProvider>)
}

it('automatically requests a managed invitation email once with its invitation credential', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'invitee' }
  sessionStorage.clear()
  sessionStorage.setItem('identity.invitation', 'invitation-secret')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 202 }))
  render(<StrictMode><QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="accepting an invitation" invitation email="person@example.test" />
  </MemoryRouter></QueryClientProvider></StrictMode>)
  await waitFor(() => expect(fetchMock).toHaveBeenCalledExactlyOnceWith('/v1/me/verification-handoff', expect.objectContaining({
    method: 'POST', body: JSON.stringify({ invitation: 'invitation-secret' }),
  })))
  expect(await screen.findByText(/delivery is not guaranteed/i)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Resend verification email' }))
  await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
  expect(fetchMock.mock.calls[1][1]?.body).toBe(JSON.stringify({ invitation: 'invitation-secret' }))
})

it('explains that using a different email requires a new invitation', async () => {
  sessionStorage.setItem('identity.invitation', 'invitation-secret')
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="accepting an invitation" invitation email="person@example.test" />
  </MemoryRouter></QueryClientProvider>)
  expect(screen.getByText(/request a new invitation/i)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Sign up with a different email' }))
  await waitFor(() => expect(auth.logout).toHaveBeenCalledWith({
    logoutParams: { returnTo: `${window.location.origin}?signup=restart` },
  }))
  expect(sessionStorage.getItem('identity.invitation')).toBeNull()
})

it('reports storage failure while clearing a failed automatic request', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'invitee' }
  sessionStorage.clear()
  vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(() => { throw new Error('storage unavailable') })
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 503 }))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="creating your organization" signup />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/unable to access browser storage/i)).toBeTruthy()
})

function renderSignup(email?: string) {
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><VerificationHelp action="creating your organization" signup email={email} /></MemoryRouter></QueryClientProvider>)
}

it('requests a verification job without sending identity fields or claiming delivery', async () => {
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 202 }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/delivery is not guaranteed/i)).toBeTruthy()
  expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-email', expect.objectContaining({
    method: 'POST', headers: { Authorization: 'Bearer access-token' },
  }))
  expect(fetchMock.mock.calls[0][1]?.body).toBeUndefined()
})

it.each([
  [429, /wait before requesting/i],
  [503, /currently unavailable.*contact support/i],
])('explains when verification email requests return %s', async (status, message) => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(message)).toBeTruthy()
})

it('shows the server retry countdown and enables resend when it ends', async () => {
  const clock = vi.spyOn(Date, 'now').mockReturnValue(Date.now())
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, {
    status: 429, headers: { 'Retry-After': '1' },
  }))
  renderHelp()
  const button = screen.getByRole('button', { name: 'Request another email' })
  fireEvent.click(button)
  expect((await screen.findByRole('status')).textContent).toBe('Try again in 0:01.')
  expect(button.hasAttribute('disabled')).toBe(true)
  clock.mockRestore()
  await waitFor(() => expect(button.hasAttribute('disabled')).toBe(false), { timeout: 3000 })
  expect(screen.getByText('You can request another verification email.')).toBeTruthy()
})

it('reports a network failure without claiming delivery', async () => {
  vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('network error'))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/unable to request a verification email/i)).toBeTruthy()
  expect(screen.queryByText(/request was accepted/i)).toBeNull()
})

it('offers sign-in recovery when requesting a verification email requires interaction', async () => {
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Consent required'), { error: 'consent_required' }))
  auth.loginWithRedirect.mockResolvedValue(undefined)
  renderHelp('person@example.test')
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'person@example.test' },
  }))
})

it('offers sign-in recovery when the verification email request is unauthorized', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 401 }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeTruthy()
})

it('tells a new user to open the verification email and offers resend', () => {
  renderSignup()
  expect(screen.getByText(/check your inbox for a verification link/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Resend verification email' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign up with a different email' })).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Continue' })).toBeNull()
})

it('shows which inbox to check when the signed-in email is known', () => {
  renderSignup('person@example.test')
  expect(screen.getByText('person@example.test').tagName).toBe('STRONG')
})

it('resends a verification email from signup without claiming delivery', async () => {
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 202 }))
  renderSignup('person@example.test')
  fireEvent.click(screen.getByRole('button', { name: 'Resend verification email' }))
  expect(await screen.findByText(/delivery is not guaranteed/i)).toBeTruthy()
  expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-email', expect.objectContaining({ method: 'POST' }))
})

it('reports when signing out to restart signup fails', async () => {
  auth.logout.mockRejectedValue(new Error('logout failed'))
  renderSignup('person@example.test')
  fireEvent.click(screen.getByRole('button', { name: 'Sign up with a different email' }))
  expect(await screen.findByText(/unable to sign out/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign up with a different email' }).hasAttribute('disabled')).toBe(false)
})
