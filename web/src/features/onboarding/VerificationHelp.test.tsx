// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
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

function mockManagedFetch(response: () => Promise<Response>) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation((input) =>
    input === '/v1/capabilities' ? Promise.resolve(Response.json({ managedVerification: true })) : response())
}

it('automatically requests a managed invitation email once with its invitation credential', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'invitee' }
  sessionStorage.clear()
  sessionStorage.setItem('identity.invitation', 'invitation-secret')
  const fetchMock = mockManagedFetch(async () => new Response(null, { status: 202 }))
  render(<StrictMode><QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="accepting an invitation" invitation email="person@example.test" />
  </MemoryRouter></QueryClientProvider></StrictMode>)
  await waitFor(() => expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-handoff', expect.objectContaining({
    method: 'POST', body: JSON.stringify({ invitation: 'invitation-secret' }),
  })))
  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Resend verification email' }))
  await waitFor(() => expect(fetchMock.mock.calls.filter(([url]) => url === '/v1/me/verification-handoff')).toHaveLength(2))
  expect(fetchMock.mock.calls.at(-1)?.[1]?.body).toBe(JSON.stringify({ invitation: 'invitation-secret' }))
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
  mockManagedFetch(async () => new Response(null, { status: 503 }))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="creating your organization" signup />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/unable to access browser storage/i)).toBeTruthy()
})

function renderSignup(email?: string) {
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><VerificationHelp action="creating your organization" signup email={email} /></MemoryRouter></QueryClientProvider>)
}

it('requests a managed verification email without sending identity fields or claiming delivery', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  const fetchMock = mockManagedFetch(async () => new Response(null, { status: 202 }))
  renderHelp()
  fireEvent.click(await screen.findByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
  expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-handoff', expect.objectContaining({
    method: 'POST', headers: { Authorization: 'Bearer access-token', 'Content-Type': 'application/json' },
    body: JSON.stringify({ invitation: null }),
  }))
})

it.each([
  [429, /wait before requesting/i],
  [503, /currently unavailable.*contact support/i],
])('explains when verification email requests return %s', async (status, message) => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  mockManagedFetch(async () => new Response(null, { status }))
  renderHelp()
  fireEvent.click(await screen.findByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(message)).toBeTruthy()
})

it('shows the server retry countdown and enables resend when it ends', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  const clock = vi.spyOn(Date, 'now').mockReturnValue(Date.now())
  mockManagedFetch(async () => new Response(null, {
    status: 429, headers: { 'Retry-After': '1' },
  }))
  renderHelp()
  const button = await screen.findByRole('button', { name: 'Request another email' })
  fireEvent.click(button)
  expect(await screen.findByText('Try again in 0:01.')).toBeTruthy()
  expect(button.hasAttribute('disabled')).toBe(true)
  clock.mockRestore()
  await waitFor(() => expect(button.hasAttribute('disabled')).toBe(false), { timeout: 3000 })
  expect(screen.getByText('You can request another verification email.')).toBeTruthy()
})

it('reports a network failure without claiming delivery', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  mockManagedFetch(async () => { throw new Error('network error') })
  renderHelp()
  fireEvent.click(await screen.findByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/unable to request a verification email/i)).toBeTruthy()
  expect(screen.queryByText(/request was accepted/i)).toBeNull()
})

it('offers sign-in recovery when requesting a verification email requires interaction', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  mockManagedFetch(async () => new Response(null, { status: 202 }))
  auth.getAccessTokenSilently.mockResolvedValueOnce('access-token')
    .mockRejectedValue(Object.assign(new Error('Consent required'), { error: 'consent_required' }))
  auth.loginWithRedirect.mockResolvedValue(undefined)
  renderHelp('person@example.test')
  fireEvent.click(await screen.findByRole('button', { name: 'Request another email' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'person@example.test' },
  }))
})

it('offers sign-in recovery when the verification email request is unauthorized', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  mockManagedFetch(async () => new Response(null, { status: 401 }))
  renderHelp()
  fireEvent.click(await screen.findByRole('button', { name: 'Request another email' }))
  expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeTruthy()
})

it('tells a new user to open the verification email and contact support when resend is disabled', () => {
  renderSignup()
  expect(screen.getByText(/open the verification link in your email/i)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Resend verification email' })).toBeNull()
  expect(screen.getByText(/contact support for help verifying your email/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign up with a different email' })).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Continue' })).toBeNull()
})

it('shows which inbox to check when the signed-in email is known', () => {
  renderSignup('person@example.test')
  expect(screen.getByText('person@example.test').tagName).toBe('STRONG')
})

it('resends a verification email from signup without claiming delivery', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  const fetchMock = mockManagedFetch(async () => new Response(null, { status: 202 }))
  renderSignup('person@example.test')
  fireEvent.click(await screen.findByRole('button', { name: 'Resend verification email' }))
  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
  expect(screen.queryByRole('alert')).toBeNull()
  expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-handoff', expect.objectContaining({ method: 'POST' }))
})

it('shows progress until an automatic email request is accepted', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'new-user' }
  sessionStorage.clear()
  let finish: ((response: Response) => void) | undefined
  mockManagedFetch(() => new Promise((resolve) => { finish = resolve }))
  renderSignup('person@example.test')

  expect(screen.getByRole('status').textContent).toMatch(/checking whether verification email is available/i)
  expect(await screen.findByText(/requesting your verification email/i)).toBeTruthy()
  expect(screen.queryByText(/your verification email has been requested/i)).toBeNull()
  await act(async () => finish?.(new Response(null, { status: 202 })))
  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
})

it('does not claim a new request when a recent automatic request was already made', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'new-user' }
  sessionStorage.clear()
  sessionStorage.setItem('identity.verification-email-request', JSON.stringify({
    context: JSON.stringify(['new-user', null]), expires: Date.now() + 60_000,
  }))
  const fetchMock = mockManagedFetch(async () => new Response(null, { status: 202 }))
  renderSignup()

  await screen.findByRole('button', { name: 'Resend verification email' })
  await waitFor(() => expect(screen.queryByRole('status')).toBeNull())
  expect(fetchMock.mock.calls.every(([url]) => url === '/v1/capabilities')).toBe(true)
})

it('retains the accepted confirmation when verification is remounted without requesting another email', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'new-user' }
  sessionStorage.clear()
  const fetchMock = mockManagedFetch(async () => new Response(null, { status: 202 }))
  const page = <QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="creating your account" signup />
  </MemoryRouter></QueryClientProvider>
  const { unmount } = render(page)

  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
  unmount()
  render(page)
  expect(await screen.findByText(/your verification email has been requested/i)).toBeTruthy()
  expect(fetchMock.mock.calls.filter(([url]) => url === '/v1/me/verification-handoff')).toHaveLength(1)
})

it('does not restore an earlier confirmation after a resend fails', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'new-user' }
  sessionStorage.clear()
  let requests = 0
  mockManagedFetch(async () => new Response(null, { status: ++requests === 1 ? 202 : 503 }))
  const page = <QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="creating your account" signup />
  </MemoryRouter></QueryClientProvider>
  const { unmount } = render(page)

  await screen.findByText(/your verification email has been requested/i)
  fireEvent.click(screen.getByRole('button', { name: 'Resend verification email' }))
  await screen.findByText(/verification email requests are currently unavailable/i)
  unmount()
  render(page)
  await screen.findByRole('button', { name: 'Resend verification email' })
  await waitFor(() => expect(screen.queryByRole('status')).toBeNull())
  expect(screen.queryByText(/your verification email has been requested/i)).toBeNull()
  expect(requests).toBe(2)
})

it('replaces automatic request progress with an error when delivery is unavailable', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  auth.user = { sub: 'new-user' }
  sessionStorage.clear()
  mockManagedFetch(async () => new Response(null, { status: 503 }))
  renderSignup()

  expect(await screen.findByText(/verification email requests are currently unavailable/i)).toBeTruthy()
  expect(screen.queryByText(/requesting your verification email/i)).toBeNull()
  expect(screen.queryByText(/your verification email has been requested/i)).toBeNull()
})

it('hides resend and offers support when the API capability is disabled', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(Response.json({ managedVerification: false }))
  renderSignup()
  expect(await screen.findByText(/contact support for help verifying your email/i)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Resend verification email' })).toBeNull()
  expect(fetchMock.mock.calls.every(([url]) => url === '/v1/capabilities')).toBe(true)
})

it.each(['missing', 'error'])('reports a %s capability failure and allows retry', async (failure) => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementationOnce(async () => {
    if (failure === 'error') throw new Error('network error')
    return Response.json({})
  }).mockResolvedValue(Response.json({ managedVerification: true }))
  renderSignup()
  expect(await screen.findByText(/unable to check whether verification resend is available/i)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Resend verification email' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByRole('button', { name: 'Resend verification email' })).toBeTruthy()
  expect(fetchMock).toHaveBeenCalledTimes(2)
})

it.each(['interaction', 'missing-token', 'unauthorized'])('offers sign-in recovery for capability %s', async (failure) => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'true')
  if (failure === 'interaction')
    auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Consent required'), { error: 'consent_required' }))
  else if (failure === 'missing-token') auth.getAccessTokenSilently.mockResolvedValue('')
  else vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 401 }))
  auth.loginWithRedirect.mockResolvedValue(undefined)
  renderHelp('person@example.test')
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'person@example.test' },
  }))
})

it.each(['ordinary', 'invitation'])('does not request verification when managed resend is disabled for %s', async (flow) => {
  const fetchMock = vi.spyOn(globalThis, 'fetch')
  auth.user = { sub: 'person' }
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>
    <VerificationHelp action="continuing" invitation={flow === 'invitation'} />
  </MemoryRouter></QueryClientProvider>)
  expect(screen.queryByRole('button', { name: /request another email|resend verification email/i })).toBeNull()
  expect(screen.getByText(/contact support for help verifying your email/i)).toBeTruthy()
  await Promise.resolve()
  expect(fetchMock).not.toHaveBeenCalled()
})

it('reports when signing out to restart signup fails', async () => {
  auth.logout.mockRejectedValue(new Error('logout failed'))
  renderSignup('person@example.test')
  fireEvent.click(screen.getByRole('button', { name: 'Sign up with a different email' }))
  expect(await screen.findByText(/unable to sign out/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign up with a different email' }).hasAttribute('disabled')).toBe(false)
})
