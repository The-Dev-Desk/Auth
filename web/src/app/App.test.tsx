// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { App } from './App'

const auth = vi.hoisted(() => ({
  loginWithRedirect: vi.fn(),
  getAccessTokenSilently: vi.fn(),
  logout: vi.fn(),
  isAuthenticated: false,
  user: undefined as { sub: string; email: string; email_verified?: boolean } | undefined,
}))
vi.mock('../brand', () => ({ brand: { name: 'Example Company', markUrl: '/brand/example.svg' } }))
vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({ isLoading: false, ...auth }),
}))

beforeEach(() => {
  auth.isAuthenticated = false
  auth.user = undefined
  auth.loginWithRedirect.mockReset().mockResolvedValue(undefined)
  auth.getAccessTokenSilently.mockReset()
  auth.logout.mockReset().mockResolvedValue(undefined)
  sessionStorage.clear()
})
afterEach(cleanup)

it('offers signup recovery on the verification waiting page without a continue or sign-out button', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  ))
  try {
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
      </QueryClientProvider>,
    )

    expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull())
    expect(screen.queryByRole('link', { name: 'Continue' })).toBeNull()
    expect(screen.getByRole('button', { name: 'Resend verification email' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Sign up with a different email' }))
    await waitFor(() => expect(auth.logout).toHaveBeenCalledWith({
      logoutParams: { returnTo: `${window.location.origin}?signup=restart` },
    }))
    expect(auth.loginWithRedirect).not.toHaveBeenCalled()
  } finally {
    fetchMock.mockRestore()
  }
})

it('hides sign-out and shows a meaningful loading state while the account loads', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  let finish: ((response: Response) => void) | undefined
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(() => new Promise((resolve) => { finish = resolve }))
  try {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
    </QueryClientProvider>)
    expect(await screen.findByText('Loading your account…')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull()
    await waitFor(() => expect(finish).toBeDefined())
    await act(async () => finish?.(new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }), {
      status: 404, headers: { 'Content-Type': 'application/problem+json' },
    })))
    expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull()
  } finally {
    fetchMock.mockRestore()
  }
})

it('opens signup after returning from sign-out', async () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?signup=restart']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledExactlyOnceWith({
    appState: { returnTo: '/' },
    authorizationParams: { screen_hint: 'signup' },
  }))
})

it('reports when restarting signup after sign-out fails', async () => {
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?signup=restart']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText(/unable to start signup/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create account' })).toBeTruthy()
})

it('explains which account to use and retains the invitation route for sign-in and signup', () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('link', { name: 'Example Company home' }).getAttribute('href')).toBe('/')
  expect(screen.getByRole('heading', { name: "You've been invited" })).toBeTruthy()
  expect(screen.getByText(/use the email address that received this invitation/i)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Example Company home' }).querySelector('img')?.getAttribute('src')).toBe('/brand/example.svg')
  expect(screen.queryByText('Your account')).toBeNull()
  expect(screen.queryByText('Identity')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/invitations/accept' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create account' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { screen_hint: 'signup' },
  })
})

it('keeps the normal welcome screen outside the invitation route', () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('heading', { name: 'Welcome to Example Company' })).toBeTruthy()
  expect(screen.getByText(/manage your organizations/i)).toBeTruthy()
})

it('offers sign-in after verification when there is no session', async () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('heading', { name: 'Continue to sign in' })).toBeTruthy()
  expect(screen.getByText(/open the invitation email again/i)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/?verification=complete' } }))
})

it('returns to an existing invitation instead of organization setup after verification', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Accept invitation' })).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Set up your organization' })).toBeNull()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('opens the invited organization after explicit acceptance', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  sessionStorage.setItem('identity.invitation', 'secret')
  const json = (body: object) => new Response(JSON.stringify(body), {
    status: 200, headers: { 'Content-Type': 'application/json' },
  })
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const path = String(input)
    if (path === '/v1/invitations/accept') return json({ organizationId: 'invited-org' })
    if (path === '/v1/me/organizations/invited-org') return json({ id: 'invited-org', name: 'Invited organization', role: 'User' })
    if (path.startsWith('/v1/users?')) return json({ items: [], nextCursor: null })
    if (path === '/v1/roles') return json([])
    throw new Error(`Unexpected request: ${path}`)
  })
  try {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/invitations/accept?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>)
    fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
    expect(await screen.findByRole('heading', { name: 'Invited organization' })).toBeTruthy()
    expect(sessionStorage.getItem('identity.invitation')).toBeNull()
    expect(screen.queryByRole('heading', { name: 'Set up your organization' })).toBeNull()
  } finally {
    fetchMock.mockRestore()
  }
})

it('resumes organization setup after the verification link with a stale email claim', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  ))
  try {
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
      </QueryClientProvider>,
    )
    expect(await screen.findByRole('heading', { name: 'Set up your organization' })).toBeTruthy()
    expect(screen.getByText('Signed in as member@example.test.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeTruthy()
    expect(screen.queryByText(/before creating your organization, verify/i)).toBeNull()
    expect(auth.loginWithRedirect).not.toHaveBeenCalled()
  } finally {
    fetchMock.mockRestore()
  }
})

it('reports when sign-in after verification cannot start', async () => {
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(await screen.findByText(/unable to start sign-in/i)).toBeTruthy()
})

it.each([false, undefined])('shows an invitation verification waiting page for an unverified claim (%s)', (emailVerified) => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: emailVerified }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Resend verification email' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Accept invitation' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull()
  expect(auth.getAccessTokenSilently).not.toHaveBeenCalled()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('offers interactive recovery from a token timeout while retaining the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Timeout'), { error: 'timeout' }))
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'I’ve verified my email' }))
  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
  }))
  expect(auth.getAccessTokenSilently).toHaveBeenCalledWith({ timeoutInSeconds: 10 })
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('offers sign-in recovery when no access token is available', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockResolvedValue('')
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('reports when interactive recovery cannot start, without losing the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Login required'), { error: 'login_required' }))
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  expect(await screen.findByText(/unable to start sign-in/i)).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('allows changing accounts without losing the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Sign in with another account' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { prompt: 'login' },
  }))
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})
